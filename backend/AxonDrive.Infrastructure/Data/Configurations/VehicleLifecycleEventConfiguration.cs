using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class VehicleLifecycleEventConfiguration : IEntityTypeConfiguration<VehicleLifecycleEvent>
{
    public void Configure(EntityTypeBuilder<VehicleLifecycleEvent> builder)
    {
        builder.ToTable("VehicleLifecycleEvents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        builder.Property(x => x.ActorUsername).HasMaxLength(256).IsRequired();
        builder.HasIndex(x => new { x.VehicleId, x.OccurredAt, x.Id });
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
