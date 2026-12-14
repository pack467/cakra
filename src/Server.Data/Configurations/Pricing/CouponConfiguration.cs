using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Pricing;

namespace Server.Data.Configurations.Pricing;

public sealed class CouponConfiguration : IEntityTypeConfiguration<Coupon>
{
    public void Configure(EntityTypeBuilder<Coupon> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("coupons");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        builder.Property(c => c.RuleJson).HasColumnName("rule_json").IsRequired();
        builder.Property(c => c.Quota).HasColumnName("quota");
        builder.Property(c => c.ExpiresAt).HasColumnName("expires_at");

        builder.HasIndex(c => c.Code).IsUnique().HasDatabaseName("ix_coupons_code");
    }
}
