using System.Diagnostics.Metrics;
using Amber.Domain.Sync.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Sync.BackgroundJobs;

/// <summary>
/// Publishes the total bytes stored across all users as the <c>amber.sync.storage.used</c> gauge.
/// It's refreshed on an interval and cached, since an observable gauge's callback can't await a
/// database query.
/// </summary>
public class SyncStorageMetricsJob : BackgroundService
{
    public const string MeterName = "Amber.Sync";

    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);

    // Past this age the cached value is dropped, so the gauge goes absent and the stale-metric
    // alert fires instead of the disk alerts running on a frozen number.
    internal static readonly TimeSpan MaxValueAge = RefreshInterval * 2;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SyncStorageMetricsJob> _logger;

    // Both written together under _lock, so a reader never pairs a value with another refresh's time.
    private readonly Lock _lock = new();

    // Null until the first refresh succeeds, so no misleading 0 is exported after a restart.
    private (long TotalStoredBytes, DateTimeOffset RefreshedAt)? _lastRefresh;

    public SyncStorageMetricsJob(
        IServiceScopeFactory scopeFactory,
        IMeterFactory meterFactory,
        TimeProvider timeProvider,
        ILogger<SyncStorageMetricsJob> logger
    )
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;

        meterFactory
            .Create(MeterName)
            .CreateObservableGauge(
                "amber.sync.storage.used",
                ObserveTotalStoredBytes,
                unit: "By",
                description: "Total size of all users' stored sync cells."
            );
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RefreshAsync(stoppingToken);
            await Task.Delay(RefreshInterval, stoppingToken);
        }
    }

    internal async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<ISyncCellRepository>();

            var total = await repository.CalculateTotalUsedStorageInBytesAsync(cancellationToken);
            lock (_lock)
            {
                _lastRefresh = (total, _timeProvider.GetUtcNow());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Keeps the last known value until it's older than MaxValueAge, rather than the job dying.
            _logger.LogError(ex, "Failed to refresh the total stored bytes metric.");
        }
    }

    internal IEnumerable<Measurement<long>> ObserveTotalStoredBytes()
    {
        (long TotalStoredBytes, DateTimeOffset RefreshedAt)? lastRefresh;
        lock (_lock)
        {
            lastRefresh = _lastRefresh;
        }

        if (
            lastRefresh is not { } refresh
            || _timeProvider.GetUtcNow() - refresh.RefreshedAt > MaxValueAge
        )
        {
            return [];
        }

        return [new Measurement<long>(refresh.TotalStoredBytes)];
    }
}
