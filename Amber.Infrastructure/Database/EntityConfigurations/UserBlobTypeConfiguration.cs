using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Amber.Infrastructure.Database.EntityConfigurations;

public class UserBlobTypeConfiguration : IEntityTypeConfiguration<UserBlob>
{
    public void Configure(EntityTypeBuilder<UserBlob> builder)
    {
        builder.ToTable("user_blobs");

        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();

        builder.Property(b => b.UserId).IsRequired();
        builder.Property(b => b.SizeInBytes).IsRequired();
        builder.Property(b => b.UploadId).HasMaxLength(1024);
        builder.Property(b => b.UploadUrlsIssuedAt).HasColumnType("timestamptz").IsRequired();
        builder.Property(b => b.CompletedAt).HasColumnType("timestamptz");

        builder.Ignore(b => b.IsPending);
        builder.Ignore(b => b.StorageKey);

        // A converted scalar rather than an owned type, so it can be part of the unique index below.
        builder
            .Property(b => b.Hash)
            .HasColumnName("Sha256")
            .HasConversion(h => h.Value, value => new BlobHash(value))
            .HasMaxLength(BlobHash.Length)
            .IsRequired();

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(b => b.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // One blob per content per user: uploading the same file again reuses it.
        builder.HasIndex(b => new { b.UserId, b.Hash }).IsUnique();

        // The cleanup job's scan.
        builder.HasIndex(b => b.UploadUrlsIssuedAt).HasFilter("\"CompletedAt\" IS NULL");
    }
}
