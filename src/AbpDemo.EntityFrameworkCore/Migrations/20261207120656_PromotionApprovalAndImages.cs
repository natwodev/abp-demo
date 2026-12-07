using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AbpDemo.Migrations
{
    /// <inheritdoc />
    public partial class PromotionApprovalAndImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SubmissionNo",
                table: "AppPromotionProgram",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "AppPromotionProgram",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubmittedById",
                table: "AppPromotionProgram",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubmittedByName",
                table: "AppPromotionProgram",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovalLevelName",
                table: "AppPromotionHistory",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovalOrder",
                table: "AppPromotionHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubmissionNo",
                table: "AppPromotionHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AppPromotionApprovalLevel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RoleName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    AllowSelfApproval = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionApprovalLevel", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionApprovalStep",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmissionNo = table.Column<int>(type: "integer", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    LevelName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RoleName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    AllowSelfApproval = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    SubmittedById = table.Column<Guid>(type: "uuid", nullable: true),
                    SubmittedByName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DecidedById = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedByName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionApprovalStep", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionApprovalStep_AppPromotionProgram_ProgramId",
                        column: x => x.ProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionImage",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    BlobName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionImage", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionImage_AppPromotionProgram_ProgramId",
                        column: x => x.ProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionApprovalLevel_Order",
                table: "AppPromotionApprovalLevel",
                column: "Order",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionApprovalStep_ProgramId_SubmissionNo_Order",
                table: "AppPromotionApprovalStep",
                columns: new[] { "ProgramId", "SubmissionNo", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionImage_ProgramId_SortOrder",
                table: "AppPromotionImage",
                columns: new[] { "ProgramId", "SortOrder" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppPromotionApprovalLevel");

            migrationBuilder.DropTable(
                name: "AppPromotionApprovalStep");

            migrationBuilder.DropTable(
                name: "AppPromotionImage");

            migrationBuilder.DropColumn(
                name: "SubmissionNo",
                table: "AppPromotionProgram");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "AppPromotionProgram");

            migrationBuilder.DropColumn(
                name: "SubmittedById",
                table: "AppPromotionProgram");

            migrationBuilder.DropColumn(
                name: "SubmittedByName",
                table: "AppPromotionProgram");

            migrationBuilder.DropColumn(
                name: "ApprovalLevelName",
                table: "AppPromotionHistory");

            migrationBuilder.DropColumn(
                name: "ApprovalOrder",
                table: "AppPromotionHistory");

            migrationBuilder.DropColumn(
                name: "SubmissionNo",
                table: "AppPromotionHistory");
        }
    }
}
