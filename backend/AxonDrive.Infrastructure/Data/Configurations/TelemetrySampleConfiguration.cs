using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class TelemetrySampleConfiguration : IEntityTypeConfiguration<TelemetrySample>
{
    public void Configure(EntityTypeBuilder<TelemetrySample> builder)
    {
        builder.ToTable("TelemetrySamples");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.SourceKind).HasMaxLength(20).IsRequired();
        builder.HasOne<VehicleDevice>().WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.DeviceId, s.Sequence }).IsUnique();
        builder.HasIndex(s => new { s.DeviceId, s.ReceivedAt });
    }
}
