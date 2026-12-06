using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VisitorTracking.Api.Migrations
{
    /// <inheritdoc />
    public partial class IndexCustomerVisitHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_PlannedVisits_CustomerId_StartedAt_Id",
                table: "PlannedVisits",
                columns: new[] { "CustomerId", "StartedAt", "Id" },
                filter: "\"StartedAt\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PlannedVisits_CustomerId_StartedAt_Id",
                table: "PlannedVisits");
        }
    }
}
