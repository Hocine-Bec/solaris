using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Data.Configurations;

/// <summary>One row per date the fleet produced on, the date its key (ADR 15, ADR 17).</summary>
public class FleetDayConfig : IEntityTypeConfiguration<FleetDay>
{
    public void Configure(EntityTypeBuilder<FleetDay> builder)
    {
        builder.ToTable("fleet_days");

        builder.HasKey(d => d.Day).HasName("pk_fleet_days");

        builder.Property(d => d.Day).HasColumnName("day");
        builder.Property(d => d.MedianRatio).HasColumnName("median_ratio");
        builder.Property(d => d.Reporting).HasColumnName("reporting").IsRequired();
        builder.Property(d => d.Running).HasColumnName("running").IsRequired();
        builder.Property(d => d.NeedsALook).HasColumnName("needs_a_look").IsRequired();
        builder.Property(d => d.ComputedAt).HasColumnName("computed_at").IsRequired();
    }
}

/// <summary>The dates whose fleet row is out of date: the date is the key, so a date already marked stays marked once.</summary>
public class FleetDirtyDayConfig : IEntityTypeConfiguration<FleetDirtyDay>
{
    public void Configure(EntityTypeBuilder<FleetDirtyDay> builder)
    {
        builder.ToTable("fleet_dirty_days");

        builder.HasKey(d => d.Day).HasName("pk_fleet_dirty_days");

        builder.Property(d => d.Day).HasColumnName("day");
    }
}
