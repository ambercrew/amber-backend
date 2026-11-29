using Amber.Domain.Users.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Amber.Infrastructure.Database.EntityConfigurations;

public class UserSessionTypeConfiguration : IEntityTypeConfiguration<UserSession>
{
    // Hex-encoded SHA-256.
    private const int TokenHashLength = 64;

    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.HasIndex(s => s.UserId).HasDatabaseName("user_sessions_user_id_index");

        // A concurrency token, so two refreshes racing on one token can't both rotate it.
        builder
            .Property(s => s.RefreshTokenHash)
            .HasMaxLength(TokenHashLength)
            .IsRequired()
            .IsConcurrencyToken();
        builder.Property(s => s.PreviousRefreshTokenHash).HasMaxLength(TokenHashLength);

        builder.Property(s => s.CreatedAt).HasColumnType("timestamptz").IsRequired();
        builder.Property(s => s.RotatedAt).HasColumnType("timestamptz").IsRequired();
        builder.Property(s => s.ExpiresAt).HasColumnType("timestamptz").IsRequired();
        // Also a concurrency token, so a rotation can't overwrite a revoke that committed after the
        // session was loaded: it fails instead of handing out tokens for a revoked session.
        builder.Property(s => s.RevokedAt).HasColumnType("timestamptz").IsConcurrencyToken();

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
