using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AxonDrive.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationRolesAndInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "OrganizationMemberships",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Member");

            migrationBuilder.CreateTable(
                name: "OrganizationInvitations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    InvitedByUserId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationInvitations", x => x.Id);
                    table.CheckConstraint("CK_OrganizationInvitation_Role", "[Role] IN ('Member','FleetManager')");
                    table.ForeignKey(
                        name: "FK_OrganizationInvitations_FleetOrganizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "FleetOrganizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrganizationInvitations_Users_InvitedByUserId",
                        column: x => x.InvitedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrganizationInvitations_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OwnershipTransferEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VehicleId = table.Column<int>(type: "int", nullable: false),
                    PreviousOwnerUserId = table.Column<int>(type: "int", nullable: true),
                    PreviousOrganizationId = table.Column<int>(type: "int", nullable: true),
                    NewOwnerUserId = table.Column<int>(type: "int", nullable: true),
                    NewOrganizationId = table.Column<int>(type: "int", nullable: true),
                    ActorUserId = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnershipTransferEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnershipTransferEvents_Users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OwnershipTransferEvents_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "VehicleId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrganizationMembership_Role",
                table: "OrganizationMemberships",
                sql: "[Role] IN ('Member','FleetManager','OrganizationAdmin')");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationInvitations_InvitedByUserId",
                table: "OrganizationInvitations",
                column: "InvitedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationInvitations_OrganizationId_UserId",
                table: "OrganizationInvitations",
                columns: new[] { "OrganizationId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationInvitations_UserId",
                table: "OrganizationInvitations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipTransferEvents_ActorUserId",
                table: "OwnershipTransferEvents",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipTransferEvents_VehicleId_OccurredAt",
                table: "OwnershipTransferEvents",
                columns: new[] { "VehicleId", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizationInvitations");

            migrationBuilder.DropTable(
                name: "OwnershipTransferEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrganizationMembership_Role",
                table: "OrganizationMemberships");

            migrationBuilder.DropColumn(
                name: "Role",
                table: "OrganizationMemberships");
        }
    }
}
