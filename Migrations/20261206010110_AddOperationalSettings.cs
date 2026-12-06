using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VisitorTracking.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddOperationalSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SystemSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShiftReminderMinutes = table.Column<int>(type: "integer", nullable: false),
                    TrackingDisconnectedMinutes = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Id);
                    table.CheckConstraint("CK_SystemSettings_AlertMinutes", "\"ShiftReminderMinutes\" BETWEEN 1 AND 120 AND \"TrackingDisconnectedMinutes\" BETWEEN 1 AND 120");
                });

            migrationBuilder.InsertData(
                table: "SystemSettings",
                columns: new[] { "Id", "Revision", "ShiftReminderMinutes", "TrackingDisconnectedMinutes" },
                values: new object[] { new Guid("6344ab53-e4c0-4bdb-b946-90e7b5ca390f"), new Guid("00000000-0000-0000-0000-000000000000"), 15, 5 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SystemSettings");
        }
    }
}
