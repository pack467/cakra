using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Policies;

namespace Server.Data.Configurations.Policies;

public sealed class PolicyConfiguration : IEntityTypeConfiguration<Policy>
{
    public void Configure(EntityTypeBuilder<Policy> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("policies");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(p => p.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(p => p.BlocklistJson).HasColumnName("blocklist_json").IsRequired();
        builder.Property(p => p.AllowlistJson).HasColumnName("allowlist_json").IsRequired();
        builder.Property(p => p.LauncherJson).HasColumnName("launcher_json").IsRequired();

        builder.HasIndex(p => p.Name).IsUnique().HasDatabaseName("ix_policies_name");
    }
}
