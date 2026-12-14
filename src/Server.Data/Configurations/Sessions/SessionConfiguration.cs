using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Auth;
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
        builder.Property(s => s.Type).HasColumnName("type").HasDefaultValue(SessionType.PrepaidGuest).IsRequired();
        builder.Property(s => s.PrepaidCredit).HasColumnName("prepaid_credit").IsRequired();
        builder.Property(s => s.Charged).HasColumnName("charged").IsRequired();
        builder.Property(s => s.StartedByOperatorId).HasColumnName("started_by_operator_id");
        builder.Property(s => s.EndedByOperatorId).HasColumnName("ended_by_operator_id");
        builder.Property(s => s.EndReason).HasColumnName("end_reason");
        builder.Property(s => s.PostpaidStatus).HasColumnName("postpaid_status").HasDefaultValue(PostpaidBillingStatus.NotApplicable).IsRequired();
        builder.Property(s => s.TenMinuteWarningSent).HasColumnName("ten_minute_warning_sent").HasDefaultValue(false).IsRequired();
        builder.Property(s => s.OneMinuteWarningSent).HasColumnName("one_minute_warning_sent").HasDefaultValue(false).IsRequired();
        builder.Property(s => s.PricingAnomalyFlagged).HasColumnName("pricing_anomaly_flagged").HasDefaultValue(false).IsRequired();
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(s => new { s.DeviceId, s.Status }).HasDatabaseName("ix_sessions_device_id_status");

        // Enforce at most one non-closed session (Active=0, Paused=1, Recovering=2) per device and per member.
        builder.HasIndex(s => s.DeviceId)
            .IsUnique()
            .HasFilter("status IN (0, 1, 2)")
            .HasDatabaseName("ix_sessions_active_device");

        builder.HasIndex(s => s.MemberId)
            .IsUnique()
            .HasFilter("member_id IS NOT NULL AND status IN (0, 1, 2)")
            .HasDatabaseName("ix_sessions_active_member");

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

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(s => s.StartedByOperatorId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(s => s.EndedByOperatorId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
