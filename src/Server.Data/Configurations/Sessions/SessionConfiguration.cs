using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Devices;
using Server.Core.Members;
using Server.Core.Pricing;
using Server.Core.Sessions;

namespace Server.Data.Configurations.Sessions;

public sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("sessions");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.DeviceId).HasColumnName("device_id").IsRequired();
        builder.Property(s => s.MemberId).HasColumnName("member_id");
        builder.Property(s => s.PlanId).HasColumnName("plan_id");
        builder.Property(s => s.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(s => s.EndedAt).HasColumnName("ended_at");
        builder.Property(s => s.LastSeenAt).HasColumnName("last_seen_at").IsRequired();
        builder.Property(s => s.Status).HasColumnName("status").IsRequired();
        builder.Property(s => s.Charged).HasColumnName("charged").IsRequired();
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(s => new { s.DeviceId, s.Status }).HasDatabaseName("ix_sessions_device_id_status");

        builder.HasOne<Device>()
            .WithMany()
            .HasForeignKey(s => s.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Member>()
            .WithMany()
            .HasForeignKey(s => s.MemberId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<PricingRuleEntry>()
            .WithMany()
            .HasForeignKey(s => s.PlanId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
