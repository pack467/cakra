using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Members;

namespace Server.Data.Configurations.Members;

public sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("wallets");

        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(w => w.MemberId).HasColumnName("member_id").IsRequired();
        builder.Property(w => w.Currency).HasColumnName("currency").HasMaxLength(8).IsRequired();

        builder.HasIndex(w => w.MemberId).IsUnique().HasDatabaseName("ix_wallets_member_id");

        builder.HasOne(w => w.Member)
            .WithOne(m => m.Wallet)
            .HasForeignKey<Wallet>(w => w.MemberId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
