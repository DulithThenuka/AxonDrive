using AxonDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AxonDrive.Infrastructure.Data.Configurations;

public sealed class FleetOrganizationConfiguration : IEntityTypeConfiguration<FleetOrganization>
{
    public void Configure(EntityTypeBuilder<FleetOrganization> b)
    {
        b.ToTable("FleetOrganizations");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.HasIndex(x => x.Name).IsUnique();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OrganizationMembershipConfiguration : IEntityTypeConfiguration<OrganizationMembership>
{
    public void Configure(EntityTypeBuilder<OrganizationMembership> b)
    {
        b.ToTable("OrganizationMemberships");
        b.HasKey(x => new { x.OrganizationId, x.UserId });
        b.HasIndex(x => x.UserId);
        b.HasOne<FleetOrganization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AddedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class VehicleOwnershipConfiguration : IEntityTypeConfiguration<VehicleOwnership>
{
    public void Configure(EntityTypeBuilder<VehicleOwnership> b)
    {
        b.ToTable("VehicleOwnerships", t => t.HasCheckConstraint("CK_VehicleOwnership_ExactlyOneOwner",
            "([OwnerUserId] IS NOT NULL AND [OrganizationId] IS NULL) OR ([OwnerUserId] IS NULL AND [OrganizationId] IS NOT NULL)"));
        b.HasKey(x => x.VehicleId);
        b.Property(x => x.VehicleId).ValueGeneratedNever();
        b.HasIndex(x => x.OwnerUserId);
        b.HasIndex(x => x.OrganizationId);
        b.HasOne<Vehicle>().WithOne().HasForeignKey<VehicleOwnership>(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FleetOrganization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
