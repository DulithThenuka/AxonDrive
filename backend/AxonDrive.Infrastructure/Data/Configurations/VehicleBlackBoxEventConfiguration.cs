using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class VehicleBlackBoxEventConfiguration : IEntityTypeConfiguration<VehicleBlackBoxEvent>
{
    public void Configure(EntityTypeBuilder<VehicleBlackBoxEvent> builder)
    {
        builder.ToTable("VehicleBlackBoxEvents");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.SourceKind).HasMaxLength(20).IsRequired();
        builder.Property(e => e.Kind).HasMaxLength(40).IsRequired();
        builder.Property(e => e.Unit).HasMaxLength(20);
        builder.Property(e => e.Detail).HasMaxLength(500).IsRequired();
        builder.HasOne<VehicleDevice>().WithMany().HasForeignKey(e => e.DeviceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.DeviceId, e.ObservedAt });
        builder.HasIndex(e => new { e.DeviceId, e.Kind, e.ContactAnchor }).IsUnique().HasFilter("[ContactAnchor] IS NOT NULL");
    }
}
