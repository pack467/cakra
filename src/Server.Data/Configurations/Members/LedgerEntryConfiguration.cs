using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Auth;
using Server.Core.Members;
using Server.Core.Shifts;

namespace Server.Data.Configurations.Members;

public sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ledger_entries");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.WalletId).HasColumnName("wallet_id").IsRequired();
        builder.Property(e => e.Amount).HasColumnName("amount").IsRequired();
        builder.Property(e => e.Kind).HasColumnName("kind").IsRequired();
        builder.Property(e => e.RefType).HasColumnName("ref_type").HasMaxLength(64);
        builder.Property(e => e.RefId).HasColumnName("ref_id").HasMaxLength(128);
        builder.Property(e => e.ShiftId).HasColumnName("shift_id");
        builder.Property(e => e.OperatorId).HasColumnName("operator_id");
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(e => new { e.WalletId, e.CreatedAt }).HasDatabaseName("ix_ledger_entries_wallet_id_created_at");

        builder.HasOne(e => e.Wallet)
            .WithMany(w => w.Entries)
            .HasForeignKey(e => e.WalletId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(e => e.ShiftId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(e => e.OperatorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
