using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VisitorTracking.Api.Data;

#nullable disable

namespace VisitorTracking.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203100000_AddUniqueUsernameIndex")]
public partial class AddUniqueUsernameIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateIndex(name: "IX_Users_Username", table: "Users", column: "Username", unique: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropIndex(name: "IX_Users_Username", table: "Users");
}
