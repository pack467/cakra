using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Auth;
using Server.Core.Pos;
using Server.Core.Shifts;

namespace Server.Data.Configurations.Pos;

public sealed class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("sales");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.ShiftId).HasColumnName("shift_id");
        builder.Property(s => s.OperatorId).HasColumnName("operator_id").IsRequired();
        builder.Property(s => s.Total).HasColumnName("total").IsRequired();
        builder.Property(s => s.PaidBy).HasColumnName("paid_by").HasMaxLength(32).IsRequired();
        builder.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(s => s.CreatedAt).HasDatabaseName("ix_sales_created_at");

        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(s => s.ShiftId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(s => s.OperatorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
