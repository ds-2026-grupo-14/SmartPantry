using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPantry.Migrations
{
    /// <inheritdoc />
    public partial class AddPantryItemNotesConsumedDateAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ConsumedDate",
                table: "AppPantryItems",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrivateNotes",
                table: "AppPantryItems",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPantryItems_State_ExpirationDate",
                table: "AppPantryItems",
                columns: new[] { "State", "ExpirationDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AppPantryItems_UserId_CreationTime",
                table: "AppPantryItems",
                columns: new[] { "UserId", "CreationTime" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AppPantryItems_State_ExpirationDate",
                table: "AppPantryItems");

            migrationBuilder.DropIndex(
                name: "IX_AppPantryItems_UserId_CreationTime",
                table: "AppPantryItems");

            migrationBuilder.DropColumn(
                name: "ConsumedDate",
                table: "AppPantryItems");

            migrationBuilder.DropColumn(
                name: "PrivateNotes",
                table: "AppPantryItems");
        }
    }
}
