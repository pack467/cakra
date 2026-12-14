using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Members;

namespace Server.Data.Configurations.Members;

public sealed class MemberConfiguration : IEntityTypeConfiguration<Member>
{
    public void Configure(EntityTypeBuilder<Member> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("members");

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(m => m.Username).HasColumnName("username").HasMaxLength(64).IsRequired();
        builder.Property(m => m.PinHash).HasColumnName("pin_hash").HasMaxLength(512).IsRequired();
        builder.Property(m => m.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
        builder.Property(m => m.Phone).HasColumnName("phone").HasMaxLength(32);
        builder.Property(m => m.LevelId).HasColumnName("level_id");
        builder.Property(m => m.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(m => m.IsActive).HasColumnName("is_active").IsRequired();

        builder.HasIndex(m => m.Username).IsUnique().HasDatabaseName("ix_members_username");

        builder.HasOne(m => m.Level)
            .WithMany()
            .HasForeignKey(m => m.LevelId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
