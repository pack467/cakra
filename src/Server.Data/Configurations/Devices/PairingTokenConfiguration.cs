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
        builder.Property(t => t.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(t => t.UsedAt).HasColumnName("used_at");

        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("ix_pairing_tokens_token_hash");
    }
}
