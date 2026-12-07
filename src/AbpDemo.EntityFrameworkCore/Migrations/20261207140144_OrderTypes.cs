using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AbpDemo.Migrations
{
    /// <inheritdoc />
    public partial class OrderTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OrderTypeId",
                table: "AppSalesOrder",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AppOrderType",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ApplyPromotion = table.Column<bool>(type: "boolean", nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppOrderType", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_OrderTypeId",
                table: "AppSalesOrder",
                column: "OrderTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_AppOrderType_Code",
                table: "AppOrderType",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppOrderType_IsDefault",
                table: "AppOrderType",
                column: "IsDefault",
                unique: true,
                filter: "\"IsDefault\" = TRUE");

            migrationBuilder.AddForeignKey(
                name: "FK_AppSalesOrder_AppOrderType_OrderTypeId",
                table: "AppSalesOrder",
                column: "OrderTypeId",
                principalTable: "AppOrderType",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppSalesOrder_AppOrderType_OrderTypeId",
                table: "AppSalesOrder");

            migrationBuilder.DropTable(
                name: "AppOrderType");

            migrationBuilder.DropIndex(
                name: "IX_AppSalesOrder_OrderTypeId",
                table: "AppSalesOrder");

            migrationBuilder.DropColumn(
                name: "OrderTypeId",
                table: "AppSalesOrder");
        }
    }
}
