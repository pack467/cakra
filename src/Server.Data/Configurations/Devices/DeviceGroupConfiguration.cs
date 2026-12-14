using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Devices;
using Server.Core.Policies;
using Server.Core.Pricing;

namespace Server.Data.Configurations.Devices;

public sealed class DeviceGroupConfiguration : IEntityTypeConfiguration<DeviceGroup>
{
    public void Configure(EntityTypeBuilder<DeviceGroup> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("device_groups");

        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(g => g.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(g => g.PcClass).HasColumnName("pc_class").IsRequired();
        builder.Property(g => g.PricingProfileId).HasColumnName("pricing_profile_id");
        builder.Property(g => g.PolicyId).HasColumnName("policy_id");

        builder.HasIndex(g => g.Name).IsUnique().HasDatabaseName("ix_device_groups_name");

        builder.HasOne<PricingProfile>()
            .WithMany()
            .HasForeignKey(g => g.PricingProfileId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<Policy>()
            .WithMany()
            .HasForeignKey(g => g.PolicyId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
