using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reemploy.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class EntraId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EntraLinkedAt",
                table: "Accounts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EntraObjectId",
                table: "Accounts",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_EntraObjectId",
                table: "Accounts",
                column: "EntraObjectId",
                unique: true,
                filter: "[EntraObjectId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Accounts_EntraObjectId",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "EntraLinkedAt",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "EntraObjectId",
                table: "Accounts");
        }
    }
}
