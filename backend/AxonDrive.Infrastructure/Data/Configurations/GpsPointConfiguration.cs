using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class GpsPointConfiguration : IEntityTypeConfiguration<GpsPoint>
{
    public void Configure(EntityTypeBuilder<GpsPoint> builder)
    {
        builder.ToTable("GpsPoints");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.SourceKind).HasMaxLength(20).IsRequired();
        builder.HasOne<VehicleDevice>().WithMany().HasForeignKey(p => p.DeviceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.DeviceId, p.Sequence }).IsUnique();
        builder.HasIndex(p => new { p.DeviceId, p.TripId, p.Ordinal }).IsUnique();
    }
}
