using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Auth;

namespace Server.Data.Configurations.Auth;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("users");

        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(u => u.Username).HasColumnName("username").HasMaxLength(64).IsRequired();
        builder.Property(u => u.PasswordHash).HasColumnName("password_hash").HasMaxLength(512).IsRequired();
        builder.Property(u => u.Role).HasColumnName("role").IsRequired();
        builder.Property(u => u.TotpSecretEnc).HasColumnName("totp_secret_enc").HasMaxLength(512);
        builder.Property(u => u.PendingTotpSecretEnc).HasColumnName("pending_totp_secret_enc").HasMaxLength(512);
        builder.Property(u => u.TwoFactorEnabled).HasColumnName("two_factor_enabled").IsRequired();
        builder.Property(u => u.LastTotpTimeStep).HasColumnName("last_totp_time_step");
        builder.Property(u => u.SecurityStamp).HasColumnName("security_stamp").HasMaxLength(64).IsRequired();
        builder.Property(u => u.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(u => u.FailedAttempts).HasColumnName("failed_attempts").IsRequired();
        builder.Property(u => u.LockedUntil).HasColumnName("locked_until");
        builder.Property(u => u.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(u => u.Username).IsUnique().HasDatabaseName("ix_users_username");
    }
}
