using Amber.Domain.Blobs.Entities;
using Amber.Domain.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Amber.Infrastructure.Database.EntityConfigurations;

public class UserBlobStateTypeConfiguration : IEntityTypeConfiguration<UserBlobState>
{
    public void Configure(EntityTypeBuilder<UserBlobState> builder)
    {
        builder.ToTable("user_blob_states");

        builder.HasKey(s => s.UserId);

        builder.Property(s => s.UsedStorageInBytes).IsRequired();
        // Columns in this table, named like "Downloads_StartedAt". FromSql only finds them under
        // these default names, whatever HasColumnName says, so the lock's SQL uses them too.
        builder.ComplexProperty(
            s => s.Downloads,
            d => d.Property(a => a.StartedAt).HasColumnType("timestamptz")
        );
        builder.ComplexProperty(
            s => s.Uploads,
            u => u.Property(a => a.StartedAt).HasColumnType("timestamptz")
        );

        builder
            .HasOne<User>()
            .WithOne()
            .HasForeignKey<UserBlobState>(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
