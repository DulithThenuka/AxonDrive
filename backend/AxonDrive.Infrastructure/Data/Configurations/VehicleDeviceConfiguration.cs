using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class VehicleDeviceConfiguration : IEntityTypeConfiguration<VehicleDevice>
{
    public void Configure(EntityTypeBuilder<VehicleDevice> builder)
    {
        builder.ToTable("VehicleDevices");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Label).IsRequired().HasMaxLength(80);
        builder.Property(d => d.Kind).IsRequired().HasMaxLength(20);
        builder.Property(d => d.PairingHash).HasMaxLength(64).IsUnicode(false);
        builder.Property(d => d.TokenHash).HasMaxLength(64).IsUnicode(false);
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(d => d.VehicleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => d.VehicleId);
    }
}
