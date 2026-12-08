using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AbpDemo.Migrations
{
    /// <inheritdoc />
    public partial class Numbering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "OrderNo",
                table: "AppSalesOrder",
                type: "character varying(128)",
                maxLength: 128,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40);

            migrationBuilder.AddColumn<Guid>(
                name: "NumberingSequenceId",
                table: "AppOrderType",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AppNumberingSequence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Template = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Digits = table.Column<int>(type: "integer", nullable: false),
                    StartNumber = table.Column<long>(type: "bigint", nullable: false),
                    Step = table.Column<long>(type: "bigint", nullable: false),
                    Reset = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    PerDistributor = table.Column<bool>(type: "boolean", nullable: false),
                    WarningNumber = table.Column<long>(type: "bigint", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppNumberingSequence", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppNumberingCounter",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    NumberingSequenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScopeKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PeriodKey = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    LastNumber = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppNumberingCounter", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppNumberingCounter_AppNumberingSequence_NumberingSequenceId",
                        column: x => x.NumberingSequenceId,
                        principalTable: "AppNumberingSequence",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppOrderType_NumberingSequenceId",
                table: "AppOrderType",
                column: "NumberingSequenceId");

            migrationBuilder.CreateIndex(
                name: "IX_AppNumberingCounter_NumberingSequenceId_ScopeKey_PeriodKey",
                table: "AppNumberingCounter",
                columns: new[] { "NumberingSequenceId", "ScopeKey", "PeriodKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppNumberingSequence_Code",
                table: "AppNumberingSequence",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AppOrderType_AppNumberingSequence_NumberingSequenceId",
                table: "AppOrderType",
                column: "NumberingSequenceId",
                principalTable: "AppNumberingSequence",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppOrderType_AppNumberingSequence_NumberingSequenceId",
                table: "AppOrderType");

            migrationBuilder.DropTable(
                name: "AppNumberingCounter");

            migrationBuilder.DropTable(
                name: "AppNumberingSequence");

            migrationBuilder.DropIndex(
                name: "IX_AppOrderType_NumberingSequenceId",
                table: "AppOrderType");

            migrationBuilder.DropColumn(
                name: "NumberingSequenceId",
                table: "AppOrderType");

            migrationBuilder.AlterColumn<string>(
                name: "OrderNo",
                table: "AppSalesOrder",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128);
        }
    }
}
