using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Pricing;

namespace Server.Data.Configurations.Pricing;

public sealed class PricingProfileConfiguration : IEntityTypeConfiguration<PricingProfile>
{
    public void Configure(EntityTypeBuilder<PricingProfile> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("pricing_profiles");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(p => p.Name).HasColumnName("name").HasMaxLength(100).IsRequired();

        builder.HasIndex(p => p.Name).IsUnique().HasDatabaseName("ix_pricing_profiles_name");
    }
}
