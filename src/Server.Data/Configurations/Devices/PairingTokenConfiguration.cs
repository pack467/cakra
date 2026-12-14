using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Devices;

namespace Server.Data.Configurations.Devices;

public sealed class PairingTokenConfiguration : IEntityTypeConfiguration<PairingToken>
{
    public void Configure(EntityTypeBuilder<PairingToken> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("pairing_tokens");

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasColumnName("token_hash").HasMaxLength(256).IsRequired();
        builder.Property(t => t.MaxUses).HasColumnName("max_uses").IsRequired();
        builder.Property(t => t.UsedCount).HasColumnName("used_count").IsRequired();
        builder.Property(t => t.Label).HasColumnName("label").HasMaxLength(100);
        builder.Property(t => t.DefaultGroupId).HasColumnName("default_group_id");
        builder.Property(t => t.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(t => t.CreatedBy).HasColumnName("created_by").HasMaxLength(128);
        builder.Property(t => t.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(t => t.UsedAt).HasColumnName("used_at");
        builder.Property(t => t.RevokedAt).HasColumnName("revoked_at");

        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("ix_pairing_tokens_token_hash");

        builder.HasOne(t => t.DefaultGroup)
            .WithMany()
            .HasForeignKey(t => t.DefaultGroupId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
