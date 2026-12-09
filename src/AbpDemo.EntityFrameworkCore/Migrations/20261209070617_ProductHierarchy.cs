using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AbpDemo.Migrations
{
    /// <inheritdoc />
    public partial class ProductHierarchy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ProductHierarchyId",
                table: "AppProduct",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PurchaseUomId",
                table: "AppProduct",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesUomId",
                table: "AppProduct",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AppProductHierarchy",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Name2 = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastModificationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastModifierId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProductHierarchy", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppProductHierarchy_AppProductHierarchy_ParentId",
                        column: x => x.ParentId,
                        principalTable: "AppProductHierarchy",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppProduct_ProductHierarchyId",
                table: "AppProduct",
                column: "ProductHierarchyId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProduct_PurchaseUomId",
                table: "AppProduct",
                column: "PurchaseUomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProduct_SalesUomId",
                table: "AppProduct",
                column: "SalesUomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProductHierarchy_Code",
                table: "AppProductHierarchy",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProductHierarchy_ParentId",
                table: "AppProductHierarchy",
                column: "ParentId");

            migrationBuilder.AddForeignKey(
                name: "FK_AppProduct_AppProductHierarchy_ProductHierarchyId",
                table: "AppProduct",
                column: "ProductHierarchyId",
                principalTable: "AppProductHierarchy",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AppProduct_AppUnitOfMeasure_PurchaseUomId",
                table: "AppProduct",
                column: "PurchaseUomId",
                principalTable: "AppUnitOfMeasure",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AppProduct_AppUnitOfMeasure_SalesUomId",
                table: "AppProduct",
                column: "SalesUomId",
                principalTable: "AppUnitOfMeasure",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppProduct_AppProductHierarchy_ProductHierarchyId",
                table: "AppProduct");

            migrationBuilder.DropForeignKey(
                name: "FK_AppProduct_AppUnitOfMeasure_PurchaseUomId",
                table: "AppProduct");

            migrationBuilder.DropForeignKey(
                name: "FK_AppProduct_AppUnitOfMeasure_SalesUomId",
                table: "AppProduct");

            migrationBuilder.DropTable(
                name: "AppProductHierarchy");

            migrationBuilder.DropIndex(
                name: "IX_AppProduct_ProductHierarchyId",
                table: "AppProduct");

            migrationBuilder.DropIndex(
                name: "IX_AppProduct_PurchaseUomId",
                table: "AppProduct");

            migrationBuilder.DropIndex(
                name: "IX_AppProduct_SalesUomId",
                table: "AppProduct");

            migrationBuilder.DropColumn(
                name: "ProductHierarchyId",
                table: "AppProduct");

            migrationBuilder.DropColumn(
                name: "PurchaseUomId",
                table: "AppProduct");

            migrationBuilder.DropColumn(
                name: "SalesUomId",
                table: "AppProduct");
        }
    }
}
