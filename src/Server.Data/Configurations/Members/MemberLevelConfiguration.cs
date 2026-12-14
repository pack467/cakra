using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Members;

namespace Server.Data.Configurations.Members;

public sealed class MemberLevelConfiguration : IEntityTypeConfiguration<MemberLevel>
{
    public void Configure(EntityTypeBuilder<MemberLevel> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("member_levels");

        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(l => l.Name).HasColumnName("name").HasMaxLength(64).IsRequired();
        builder.Property(l => l.DiscountPercent).HasColumnName("discount_percent").IsRequired();

        builder.HasIndex(l => l.Name).IsUnique().HasDatabaseName("ix_member_levels_name");
    }
}
