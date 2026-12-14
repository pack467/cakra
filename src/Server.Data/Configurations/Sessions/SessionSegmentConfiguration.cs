using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Server.Core.Devices;
using Server.Core.Pricing;
using Server.Core.Sessions;

namespace Server.Data.Configurations.Sessions;

public sealed class SessionSegmentConfiguration : IEntityTypeConfiguration<SessionSegment>
{
    public void Configure(EntityTypeBuilder<SessionSegment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("session_segments");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.SessionId).HasColumnName("session_id").IsRequired();
        builder.Property(s => s.Sequence).HasColumnName("sequence").IsRequired();
        builder.Property(s => s.DeviceId).HasColumnName("device_id").IsRequired();
        builder.Property(s => s.PcClass).HasColumnName("pc_class").IsRequired();
        builder.Property(s => s.PricingProfileId).HasColumnName("pricing_profile_id");
        builder.Property(s => s.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(s => s.EndedAt).HasColumnName("ended_at");
        builder.Property(s => s.IsBillable).HasColumnName("is_billable").IsRequired();
        builder.Property(s => s.Kind).HasColumnName("kind").IsRequired();
        builder.Property(s => s.Charged).HasColumnName("charged").IsRequired();
        builder.Property(s => s.Notes).HasColumnName("notes").HasMaxLength(256);

        builder.HasIndex(s => new { s.SessionId, s.Sequence })
            .IsUnique()
            .HasDatabaseName("ix_session_segments_session_id_sequence");

        builder.HasOne(s => s.Session)
            .WithMany(s => s.Segments)
            .HasForeignKey(s => s.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Device>()
            .WithMany()
            .HasForeignKey(s => s.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<PricingProfile>()
            .WithMany()
            .HasForeignKey(s => s.PricingProfileId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
