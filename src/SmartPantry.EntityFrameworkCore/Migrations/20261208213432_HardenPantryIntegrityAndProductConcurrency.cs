using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPantry.Migrations
{
    /// <inheritdoc />
    public partial class HardenPantryIntegrityAndProductConcurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppPantryItems_AppProducts_ProductId",
                table: "AppPantryItems");

            migrationBuilder.AddColumn<string>(
                name: "ConcurrencyStamp",
                table: "AppProducts",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(
                "UPDATE AppProducts SET ConcurrencyStamp = REPLACE(CONVERT(nvarchar(36), NEWID()), '-', '') WHERE ConcurrencyStamp = '';");

            migrationBuilder.Sql(
                "DELETE FROM AppPantryItems WHERE UserId NOT IN (SELECT Id FROM AbpUsers);");

            migrationBuilder.Sql(
                "UPDATE AppPantryItems SET Unit = N'units' WHERE LOWER(LTRIM(RTRIM(Unit))) IN (N'unidades', N'unidad');");

            migrationBuilder.AddForeignKey(
                name: "FK_AppPantryItems_AbpUsers_UserId",
                table: "AppPantryItems",
                column: "UserId",
                principalTable: "AbpUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AppPantryItems_AppProducts_ProductId",
                table: "AppPantryItems",
                column: "ProductId",
                principalTable: "AppProducts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppPantryItems_AbpUsers_UserId",
                table: "AppPantryItems");

            migrationBuilder.DropForeignKey(
                name: "FK_AppPantryItems_AppProducts_ProductId",
                table: "AppPantryItems");

            migrationBuilder.DropColumn(
                name: "ConcurrencyStamp",
                table: "AppProducts");

            migrationBuilder.AddForeignKey(
                name: "FK_AppPantryItems_AppProducts_ProductId",
                table: "AppPantryItems",
                column: "ProductId",
                principalTable: "AppProducts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
