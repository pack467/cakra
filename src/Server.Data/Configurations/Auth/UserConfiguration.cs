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
        builder.Property(u => u.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(u => u.FailedAttempts).HasColumnName("failed_attempts").IsRequired();
        builder.Property(u => u.LockedUntil).HasColumnName("locked_until");

        builder.HasIndex(u => u.Username).IsUnique().HasDatabaseName("ix_users_username");
    }
}
