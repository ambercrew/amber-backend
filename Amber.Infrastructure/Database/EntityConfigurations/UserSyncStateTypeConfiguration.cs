using Amber.Domain.Sync.Entities;
using Amber.Domain.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Amber.Infrastructure.Database.EntityConfigurations;

public class UserSyncStateTypeConfiguration : IEntityTypeConfiguration<UserSyncState>
{
    public void Configure(EntityTypeBuilder<UserSyncState> builder)
    {
        builder.ToTable("user_sync_states");

        builder.HasKey(s => s.UserId);

        builder.Property(s => s.LastServerSeq).IsRequired();
        builder.Property(s => s.UsedStorageInBytes).IsRequired();
        builder.Property(s => s.LastWrittenAt).HasColumnType("timestamptz");

        builder
            .HasOne<User>()
            .WithOne()
            .HasForeignKey<UserSyncState>(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
