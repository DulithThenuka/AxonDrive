using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class DiagnosticScanConfiguration : IEntityTypeConfiguration<DiagnosticScan>
{
    public void Configure(EntityTypeBuilder<DiagnosticScan> b)
    {
        b.ToTable("DiagnosticScans");
        b.HasKey(x => x.Id);
        b.Property(x => x.SourceKind).HasMaxLength(20).IsRequired();
        b.Property(x => x.ConfirmedJson).HasMaxLength(1024).IsRequired();
        b.Property(x => x.PendingJson).HasMaxLength(1024).IsRequired();
        b.HasOne<VehicleDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.DeviceId, x.Sequence }).IsUnique();
    }
}

public sealed class DiagnosticFaultConfiguration : IEntityTypeConfiguration<DiagnosticFault>
{
    public void Configure(EntityTypeBuilder<DiagnosticFault> b)
    {
        b.ToTable("DiagnosticFaults");
        b.HasKey(x => new { x.DeviceId, x.Code });
        b.Property(x => x.Code).HasMaxLength(5).IsRequired();
        b.Property(x => x.State).HasMaxLength(16).IsRequired();
        b.HasOne<VehicleDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.DeviceId, x.State, x.StateChangedAt });
    }
}
