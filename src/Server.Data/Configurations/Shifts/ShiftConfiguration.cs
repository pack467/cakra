using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Auth;
using Server.Core.Shifts;

namespace Server.Data.Configurations.Shifts;

public sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("shifts");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.OperatorId).HasColumnName("operator_id").IsRequired();
        builder.Property(s => s.OpenedAt).HasColumnName("opened_at").IsRequired();
        builder.Property(s => s.ClosedAt).HasColumnName("closed_at");
        builder.Property(s => s.OpeningCash).HasColumnName("opening_cash").IsRequired();
        builder.Property(s => s.ClosingCash).HasColumnName("closing_cash");
        builder.Property(s => s.ExpectedCash).HasColumnName("expected_cash");
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(s => new { s.OperatorId, s.OpenedAt }).HasDatabaseName("ix_shifts_operator_id_opened_at");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(s => s.OperatorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
