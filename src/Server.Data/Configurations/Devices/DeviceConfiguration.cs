using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Devices;

namespace Server.Data.Configurations.Devices;

public sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("devices");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(d => d.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(d => d.Hostname).HasColumnName("hostname").HasMaxLength(100);
        builder.Property(d => d.GroupId).HasColumnName("group_id");
        builder.Property(d => d.Mac).HasColumnName("mac").HasMaxLength(32).IsRequired();
        builder.Property(d => d.MachineFingerprint).HasColumnName("machine_fingerprint").HasMaxLength(128);
        builder.Property(d => d.Ip).HasColumnName("ip").HasMaxLength(64);
        builder.Property(d => d.TokenHash).HasColumnName("token_hash").HasMaxLength(256);
        builder.Property(d => d.Status).HasColumnName("status").IsRequired();
        builder.Property(d => d.LastSeenAt).HasColumnName("last_seen_at");
        builder.Property(d => d.ClientVersion).HasColumnName("client_version").HasMaxLength(32);
        builder.Property(d => d.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(d => d.RevokedAt).HasColumnName("revoked_at");

        builder.HasIndex(d => d.Mac).IsUnique().HasDatabaseName("ix_devices_mac");
        builder.HasIndex(d => d.MachineFingerprint).HasDatabaseName("ix_devices_machine_fingerprint");

        builder.HasOne(d => d.Group)
            .WithMany(g => g.Devices)
            .HasForeignKey(d => d.GroupId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
