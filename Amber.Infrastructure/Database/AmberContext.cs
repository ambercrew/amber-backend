using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Common;
using Amber.Domain.Sync.Entities;
using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Database.EntityConfigurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Amber.Infrastructure.Database;

public class AmberContext(DbContextOptions<AmberContext> options) : DbContext(options)
{
    public DbSet<User> Users { get; set; }
    public DbSet<SyncCell> SyncCells { get; set; }
    public DbSet<UserSyncState> UserSyncStates { get; set; }
    public DbSet<UserSession> UserSessions { get; set; }
    public DbSet<UserBlob> UserBlobs { get; set; }
    public DbSet<UserBlobState> UserBlobStates { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UserEntityTypeConfiguration).Assembly);

        UseUtcDateTimes(modelBuilder);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<UserId>().HaveConversion<EntityIdConverter<UserId, Guid>>();
        configurationBuilder
            .Properties<UserSessionId>()
            .HaveConversion<EntityIdConverter<UserSessionId, Guid>>();
        configurationBuilder.Properties<BlobId>().HaveConversion<EntityIdConverter<BlobId, Guid>>();
    }

    /// <summary>Stores an id as its bare value.</summary>
    private class EntityIdConverter<TId, TValue>()
        : ValueConverter<TId, TValue>(id => id.Value, value => Create(value))
        where TId : struct, IEntityId<TId, TValue>
        where TValue : notnull
    {
        // Expression trees can't call a static abstract member directly.
        private static TId Create(TValue value) => TId.From(value);
    }

    private static void UseUtcDateTimes(ModelBuilder modelBuilder)
    {
        // Copied from: https://stackoverflow.com/a/61243301
        var dateTimeConverter = new ValueConverter<DateTime, DateTime>(
            v => v.ToUniversalTime(),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc)
        );

        var nullableDateTimeConverter = new ValueConverter<DateTime?, DateTime?>(
            v => v.HasValue ? v.Value.ToUniversalTime() : v,
            v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v
        );

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsKeyless)
            {
                continue;
            }

            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTime))
                {
                    property.SetValueConverter(dateTimeConverter);
                }
                else if (property.ClrType == typeof(DateTime?))
                {
                    property.SetValueConverter(nullableDateTimeConverter);
                }
            }
        }
    }
}
