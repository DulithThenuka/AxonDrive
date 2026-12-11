using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AxonDrive.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTelemetryHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TelemetrySamples",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SourceKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SpeedKph = table.Column<double>(type: "float", nullable: true),
                    EngineRpm = table.Column<double>(type: "float", nullable: true),
                    CoolantCelsius = table.Column<double>(type: "float", nullable: true),
                    BatteryVolts = table.Column<double>(type: "float", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TelemetrySamples", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TelemetrySamples_VehicleDevices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "VehicleDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TelemetrySamples_DeviceId_ReceivedAt",
                table: "TelemetrySamples",
                columns: new[] { "DeviceId", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TelemetrySamples_DeviceId_Sequence",
                table: "TelemetrySamples",
                columns: new[] { "DeviceId", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TelemetrySamples");
        }
    }
}
