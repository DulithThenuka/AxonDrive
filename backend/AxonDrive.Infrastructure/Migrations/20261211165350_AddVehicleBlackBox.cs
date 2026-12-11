using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AxonDrive.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleBlackBox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VehicleBlackBoxEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ObservedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: true),
                    PreviousSequence = table.Column<int>(type: "int", nullable: true),
                    ContactAnchor = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Value = table.Column<double>(type: "float", nullable: true),
                    Unit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleBlackBoxEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleBlackBoxEvents_VehicleDevices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "VehicleDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleBlackBoxEvents_DeviceId_Kind_ContactAnchor",
                table: "VehicleBlackBoxEvents",
                columns: new[] { "DeviceId", "Kind", "ContactAnchor" },
                unique: true,
                filter: "[ContactAnchor] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleBlackBoxEvents_DeviceId_ObservedAt",
                table: "VehicleBlackBoxEvents",
                columns: new[] { "DeviceId", "ObservedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VehicleBlackBoxEvents");
        }
    }
}
