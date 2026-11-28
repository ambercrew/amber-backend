using System.Diagnostics.Metrics;
using Amber.Application.Sync.BackgroundJobs;
using Amber.Domain.Sync.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Tests.Sync.BackgroundJobs;

[TestClass]
public class SyncStorageMetricsJobTests
{
    private SyncStorageMetricsJob _job = null!;
    private ISyncCellRepository _syncCellRepository = null!;
    private Meter _meter = null!;
    private TimeProvider _timeProvider = null!;
    private DateTimeOffset _now;

    [TestInitialize]
    public void Initialize()
    {
        _syncCellRepository = Substitute.For<ISyncCellRepository>();

        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(ISyncCellRepository)).Returns(_syncCellRepository);

        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(serviceProvider);

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        _meter = new Meter(SyncStorageMetricsJob.MeterName);
        var meterFactory = Substitute.For<IMeterFactory>();
        meterFactory.Create(Arg.Any<MeterOptions>()).Returns(_meter);

        _now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        _timeProvider = Substitute.For<TimeProvider>();
        _timeProvider.GetUtcNow().Returns(_ => _now);

        _job = new SyncStorageMetricsJob(
            scopeFactory,
            meterFactory,
            _timeProvider,
            Substitute.For<ILogger<SyncStorageMetricsJob>>()
        );
    }

    [TestCleanup]
    public void Cleanup()
    {
        _meter.Dispose();
    }

    [TestMethod]
    public void ObserveTotalStoredBytes_NotRefreshedYet_ReturnsNoMeasurement()
    {
        // Arrange

        // No refresh has run yet.

        // Act

        var actual = _job.ObserveTotalStoredBytes();

        // Assert

        actual.Should().BeEmpty();
    }

    [TestMethod]
    public async Task ObserveTotalStoredBytes_AfterRefresh_ReturnsRepositoryTotal()
    {
        // Arrange

        _syncCellRepository
            .CalculateTotalUsedStorageInBytesAsync(Arg.Any<CancellationToken>())
            .Returns(1234L);
        await _job.RefreshAsync(CancellationToken.None);

        // Act

        var actual = _job.ObserveTotalStoredBytes();

        // Assert

        actual.Select(m => m.Value).Should().Equal(1234L);
    }

    [TestMethod]
    public async Task RefreshAsync_RepositoryThrows_KeepsLastKnownValue()
    {
        // Arrange

        _syncCellRepository
            .CalculateTotalUsedStorageInBytesAsync(Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(1234L),
                _ => throw new InvalidOperationException("db down")
            );
        await _job.RefreshAsync(CancellationToken.None);

        // Act

        await _job.RefreshAsync(CancellationToken.None);

        // Assert

        _job.ObserveTotalStoredBytes().Select(m => m.Value).Should().Equal(1234L);
    }

    [TestMethod]
    public async Task ObserveTotalStoredBytes_LastRefreshOlderThanMaxAge_ReturnsNoMeasurement()
    {
        // Arrange

        _syncCellRepository
            .CalculateTotalUsedStorageInBytesAsync(Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult(1234L),
                _ => throw new InvalidOperationException("db down")
            );
        await _job.RefreshAsync(CancellationToken.None);
        _now += SyncStorageMetricsJob.MaxValueAge + TimeSpan.FromSeconds(1);
        await _job.RefreshAsync(CancellationToken.None);

        // Act

        var actual = _job.ObserveTotalStoredBytes();

        // Assert

        actual.Should().BeEmpty();
    }
}
