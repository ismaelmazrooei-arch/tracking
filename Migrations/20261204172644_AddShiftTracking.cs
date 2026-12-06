using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace VisitorTracking.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddShiftTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkShifts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitorId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: true),
                    SupervisorId = table.Column<Guid>(type: "uuid", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LatestPoint = table.Column<Point>(type: "geography (point)", nullable: true),
                    LatestObservedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LatestReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LatestAccuracy = table.Column<double>(type: "double precision", nullable: true),
                    LatestSpeed = table.Column<double>(type: "double precision", nullable: true),
                    LatestHeading = table.Column<double>(type: "double precision", nullable: true),
                    LatestAltitude = table.Column<double>(type: "double precision", nullable: true),
                    LatestBattery = table.Column<double>(type: "double precision", nullable: true),
                    LatestDeviceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LatestSequence = table.Column<long>(type: "bigint", nullable: true),
                    ProjectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkShifts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkShifts_Users_VisitorId",
                        column: x => x.VisitorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VisitorLocations",
                columns: table => new
                {
                    ShiftId = table.Column<Guid>(type: "uuid", nullable: false),
                    BucketStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ObservedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Location = table.Column<Point>(type: "geography (point)", nullable: false),
                    Accuracy = table.Column<double>(type: "double precision", nullable: true),
                    Speed = table.Column<double>(type: "double precision", nullable: true),
                    Heading = table.Column<double>(type: "double precision", nullable: true),
                    Altitude = table.Column<double>(type: "double precision", nullable: true),
                    BatteryLevel = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisitorLocations", x => new { x.ShiftId, x.BucketStart });
                    table.ForeignKey(
                        name: "FK_VisitorLocations_WorkShifts_ShiftId",
                        column: x => x.ShiftId,
                        principalTable: "WorkShifts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VisitorLocations_Location",
                table: "VisitorLocations",
                column: "Location")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "IX_VisitorLocations_ObservedAt",
                table: "VisitorLocations",
                column: "ObservedAt");

            migrationBuilder.CreateIndex(
                name: "IX_WorkShifts_VisitorId",
                table: "WorkShifts",
                column: "VisitorId",
                unique: true,
                filter: "\"EndedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WorkShifts_VisitorId_StartedAt",
                table: "WorkShifts",
                columns: new[] { "VisitorId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VisitorLocations");

            migrationBuilder.DropTable(
                name: "WorkShifts");
        }
    }
}
