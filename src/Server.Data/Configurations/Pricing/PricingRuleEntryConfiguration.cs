using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Pricing;

namespace Server.Data.Configurations.Pricing;

public sealed class PricingRuleEntryConfiguration : IEntityTypeConfiguration<PricingRuleEntry>
{
    public void Configure(EntityTypeBuilder<PricingRuleEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("pricing_rules");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(r => r.ProfileId).HasColumnName("profile_id").IsRequired();
        builder.Property(r => r.Kind).HasColumnName("kind").HasMaxLength(64).IsRequired();
        builder.Property(r => r.ParamsJson).HasColumnName("params_json").IsRequired();
        builder.Property(r => r.Priority).HasColumnName("priority").IsRequired();

        builder.HasIndex(r => new { r.ProfileId, r.Priority }).HasDatabaseName("ix_pricing_rules_profile_id_priority");

        builder.HasOne(r => r.Profile)
            .WithMany(p => p.Rules)
            .HasForeignKey(r => r.ProfileId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
