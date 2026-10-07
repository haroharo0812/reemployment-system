using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reemploy.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class Matching : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ConsiderationRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApplicationId = table.Column<int>(type: "int", nullable: false),
                    DepartmentId = table.Column<int>(type: "int", nullable: false),
                    Message = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RequestedById = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Response = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    RespondedById = table.Column<int>(type: "int", nullable: true),
                    RespondedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsiderationRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConsiderationRequests_Accounts_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ConsiderationRequests_Accounts_RespondedById",
                        column: x => x.RespondedById,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ConsiderationRequests_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ConsiderationRequests_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DeptInterests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApplicationId = table.Column<int>(type: "int", nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: true),
                    DepartmentId = table.Column<int>(type: "int", nullable: false),
                    AccountId = table.Column<int>(type: "int", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeptInterests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeptInterests_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DeptInterests_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DeptInterests_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DeptInterests_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConsiderationRequests_ApplicationId_DepartmentId",
                table: "ConsiderationRequests",
                columns: new[] { "ApplicationId", "DepartmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConsiderationRequests_DepartmentId",
                table: "ConsiderationRequests",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ConsiderationRequests_RequestedById",
                table: "ConsiderationRequests",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_ConsiderationRequests_RespondedById",
                table: "ConsiderationRequests",
                column: "RespondedById");

            migrationBuilder.CreateIndex(
                name: "IX_DeptInterests_AccountId",
                table: "DeptInterests",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_DeptInterests_ApplicationId_DepartmentId",
                table: "DeptInterests",
                columns: new[] { "ApplicationId", "DepartmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_DeptInterests_DepartmentId",
                table: "DeptInterests",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_DeptInterests_PostId",
                table: "DeptInterests",
                column: "PostId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConsiderationRequests");

            migrationBuilder.DropTable(
                name: "DeptInterests");
        }
    }
}
