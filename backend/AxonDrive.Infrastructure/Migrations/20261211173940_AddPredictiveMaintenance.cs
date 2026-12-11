using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AxonDrive.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPredictiveMaintenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MaintenanceSchedules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VehicleId = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DiagnosticCode = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true),
                    IntervalDays = table.Column<int>(type: "int", nullable: true),
                    IntervalKm = table.Column<decimal>(type: "decimal(12,1)", precision: 12, scale: 1, nullable: true),
                    BaselineDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BaselineMileage = table.Column<decimal>(type: "decimal(12,1)", precision: 12, scale: 1, nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "decimal(14,2)", precision: 14, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    Closed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceSchedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaintenanceSchedules_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "VehicleId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MaintenanceRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VehicleId = table.Column<int>(type: "int", nullable: false),
                    ScheduleId = table.Column<int>(type: "int", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ServiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Mileage = table.Column<decimal>(type: "decimal(12,1)", precision: 12, scale: 1, nullable: false),
                    Parts = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Cost = table.Column<decimal>(type: "decimal(14,2)", precision: 14, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    ActorUserId = table.Column<int>(type: "int", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaintenanceRecords_MaintenanceSchedules_ScheduleId",
                        column: x => x.ScheduleId,
                        principalTable: "MaintenanceSchedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MaintenanceRecords_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "VehicleId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceRecords_ScheduleId",
                table: "MaintenanceRecords",
                column: "ScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceRecords_VehicleId_ServiceDate",
                table: "MaintenanceRecords",
                columns: new[] { "VehicleId", "ServiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceSchedules_VehicleId_Closed",
                table: "MaintenanceSchedules",
                columns: new[] { "VehicleId", "Closed" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaintenanceRecords");

            migrationBuilder.DropTable(
                name: "MaintenanceSchedules");
        }
    }
}
