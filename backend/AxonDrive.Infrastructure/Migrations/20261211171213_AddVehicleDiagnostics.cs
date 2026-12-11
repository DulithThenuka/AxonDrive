using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AxonDrive.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleDiagnostics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DiagnosticFaults",
                columns: table => new
                {
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    State = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    FirstReportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastReportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StateChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastScanSequence = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiagnosticFaults", x => new { x.DeviceId, x.Code });
                    table.ForeignKey(
                        name: "FK_DiagnosticFaults_VehicleDevices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "VehicleDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DiagnosticScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SourceKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ConfirmedJson = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false),
                    PendingJson = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiagnosticScans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiagnosticScans_VehicleDevices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "VehicleDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DiagnosticFaults_DeviceId_State_StateChangedAt",
                table: "DiagnosticFaults",
                columns: new[] { "DeviceId", "State", "StateChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DiagnosticScans_DeviceId_Sequence",
                table: "DiagnosticScans",
                columns: new[] { "DeviceId", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DiagnosticFaults");

            migrationBuilder.DropTable(
                name: "DiagnosticScans");
        }
    }
}
