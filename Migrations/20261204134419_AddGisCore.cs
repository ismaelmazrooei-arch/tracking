using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VisitorTracking.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddGisCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "Zones",
                type: "character varying(48)",
                maxLength: 48,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Zones" SET "Code" = 'ZONE-' || UPPER("Id"::text);
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                table: "Zones",
                type: "character varying(48)",
                maxLength: 48,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(48)",
                oldMaxLength: 48,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Zones",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateIndex(
                name: "IX_Zones_Boundary",
                table: "Zones",
                column: "Boundary")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "IX_Zones_Code",
                table: "Zones",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Location",
                table: "Customers",
                column: "Location")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.Sql("""
                CREATE INDEX "IX_Zones_Boundary_Geometry" ON "Zones" USING GIST (("Boundary"::geometry));
                CREATE INDEX "IX_Customers_Location_Geometry" ON "Customers" USING GIST (("Location"::geometry));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX "IX_Zones_Boundary_Geometry";
                DROP INDEX "IX_Customers_Location_Geometry";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Zones_Boundary",
                table: "Zones");

            migrationBuilder.DropIndex(
                name: "IX_Zones_Code",
                table: "Zones");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Location",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Zones");
        }
    }
}
