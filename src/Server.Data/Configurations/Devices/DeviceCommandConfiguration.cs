using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Devices;

namespace Server.Data.Configurations.Devices;

public sealed class DeviceCommandConfiguration : IEntityTypeConfiguration<DeviceCommand>
{
    public void Configure(EntityTypeBuilder<DeviceCommand> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("commands");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.DeviceId).HasColumnName("device_id").IsRequired();
        builder.Property(c => c.Type).HasColumnName("type").HasMaxLength(64).IsRequired();
        builder.Property(c => c.PayloadJson).HasColumnName("payload_json").IsRequired();
        builder.Property(c => c.IssuedAt).HasColumnName("issued_at").IsRequired();
        builder.Property(c => c.AckedAt).HasColumnName("acked_at");
        builder.Property(c => c.Status).HasColumnName("status").IsRequired();
        builder.Property(c => c.Attempts).HasColumnName("attempts").IsRequired();
        builder.Property(c => c.Error).HasColumnName("error").HasMaxLength(512);

        builder.HasIndex(c => new { c.DeviceId, c.Status }).HasDatabaseName("ix_commands_device_id_status");

        builder.HasOne(c => c.Device)
            .WithMany()
            .HasForeignKey(c => c.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
