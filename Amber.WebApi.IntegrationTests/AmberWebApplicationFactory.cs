using Amber.Application.Blobs.BackgroundJobs;
using Amber.Application.Services;
using Amber.Application.Sync.BackgroundJobs;
using Amber.Application.Users.Services;
using Amber.Infrastructure.Database;
using Amber.WebApi.IntegrationTests.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Amber.WebApi.IntegrationTests;

/// <param name="settings">Configuration values overriding the app's, e.g. <c>Jwt:AllowLegacyTokens</c>.</param>
internal class AmberWebApplicationFactory(IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>,
        IDisposable
{
    private SqliteConnection _connection = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        _connection = new SqliteConnection("Filename=:memory:");
        _connection.CreateFunction("now", () => DateTime.Now);
        _connection.Open();

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<AmberContext>>();
            services.RemoveAll<IRandomGenerator>();
            services.RemoveAll<IEmailService>();

            // Their background queries would share the single SQLite connection with requests,
            // which Microsoft.Data.Sqlite doesn't allow.
            foreach (var job in new[] { typeof(SyncStorageMetricsJob), typeof(BlobCleanupJob) })
            {
                services.Remove(
                    services.Single(d =>
                        d.ServiceType == typeof(IHostedService) && d.ImplementationType == job
                    )
                );
            }

            services.AddSingleton<IEmailService>(Substitute.For<IEmailService>());
            services.AddSingleton<IRandomGenerator, TestRandomGenerator>();
            services.AddDbContextPool<AmberContext>(options => options.UseSqlite(_connection));
        });
    }

    public new void Dispose()
    {
        base.Dispose();
        _connection.Dispose();
    }
}
