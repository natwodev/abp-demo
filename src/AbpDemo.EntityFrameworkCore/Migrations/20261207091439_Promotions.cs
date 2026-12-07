using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AbpDemo.Migrations
{
    /// <inheritdoc />
    public partial class Promotions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppCustomerClass",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppCustomerClass", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppCustomerGroup",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppCustomerGroup", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppProductClass",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProductClass", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppProductClass_AppProductClass_ParentId",
                        column: x => x.ParentId,
                        principalTable: "AppProductClass",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppProductGroup",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProductGroup", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionBudget",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    AllocateTo = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ApplyFor = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TotalBudget = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    AllocatedBudget = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UsedBudget = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    RemainingBudget = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionBudget", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionChannel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionChannel", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionDimension",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    DimensionType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ProductBasedType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    SupportedOperators = table.Column<string>(type: "text", nullable: false),
                    AllowedPromotionTypes = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionDimension", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionPredicatePreset",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PromotionType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    RuleTreeJson = table.Column<string>(type: "text", nullable: false),
                    IsShared = table.Column<bool>(type: "boolean", nullable: false),
                    ExtraProperties = table.Column<string>(type: "text", nullable: false),
                    ConcurrencyStamp = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionPredicatePreset", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionProgram",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    PromotionType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ApplyFor = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    PromoBy = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    BreakBy = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    PromoEndDate = table.Column<bool>(type: "boolean", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    DocStatus = table.Column<int>(type: "integer", nullable: false),
                    PromoPriorityOrder = table.Column<int>(type: "integer", nullable: false),
                    SelectionMode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ExclusivityGroupCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    AutoAddFreeItem = table.Column<bool>(type: "boolean", nullable: false),
                    ApplyOnlyThisPromo = table.Column<bool>(type: "boolean", nullable: false),
                    FirstOrderByCustomer = table.Column<bool>(type: "boolean", nullable: false),
                    FirstOrderByPromoProgram = table.Column<bool>(type: "boolean", nullable: false),
                    DeductDiscountedAmountOfQuantity = table.Column<bool>(type: "boolean", nullable: false),
                    PopupToSelectFreeItem = table.Column<bool>(type: "boolean", nullable: false),
                    AllowInSuggestions = table.Column<bool>(type: "boolean", nullable: false),
                    SuggestionThresholdType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    SuggestionThresholdValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    RuleTreeJson = table.Column<string>(type: "text", nullable: false),
                    RuleTreeVersion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RuleHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExtraProperties = table.Column<string>(type: "text", nullable: false),
                    ConcurrencyStamp = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastModificationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastModifierId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    DeleterId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletionTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionProgram", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppSalesChannel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSalesChannel", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppSalesChannel_AppSalesChannel_ParentId",
                        column: x => x.ParentId,
                        principalTable: "AppSalesChannel",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppTerritory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppTerritory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppTerritory_AppTerritory_ParentId",
                        column: x => x.ParentId,
                        principalTable: "AppTerritory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppUnitOfMeasure",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUnitOfMeasure", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionBreak",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Idx = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    BreakValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Discount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MaxCount = table.Column<int>(type: "integer", nullable: false),
                    UpperLimit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PromotionBudgetId = table.Column<Guid>(type: "uuid", nullable: true),
                    SuggestedThresholdType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    SuggestedThresholdValue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionBreak", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionBreak_AppPromotionBudget_PromotionBudgetId",
                        column: x => x.PromotionBudgetId,
                        principalTable: "AppPromotionBudget",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionBreak_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionComment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionComment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionComment_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionExclusion",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExcludedPromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionExclusion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionExclusion_AppPromotionProgram_ExcludedPromotion~",
                        column: x => x.ExcludedPromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionExclusion_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionHistory_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppCompany",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    TerritoryId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppCompany", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppCompany_AppTerritory_TerritoryId",
                        column: x => x.TerritoryId,
                        principalTable: "AppTerritory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppProduct",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ProductClassId = table.Column<Guid>(type: "uuid", nullable: false),
                    BaseUomId = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProduct", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppProduct_AppProductClass_ProductClassId",
                        column: x => x.ProductClassId,
                        principalTable: "AppProductClass",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppProduct_AppUnitOfMeasure_BaseUomId",
                        column: x => x.BaseUomId,
                        principalTable: "AppUnitOfMeasure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppSalesPerson",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSalesPerson", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppSalesPerson_AppCompany_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "AppCompany",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppWarehouse",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppWarehouse", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppWarehouse_AppCompany_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "AppCompany",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppProductGroupItem",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProductGroupItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppProductGroupItem_AppProductGroup_ProductGroupId",
                        column: x => x.ProductGroupId,
                        principalTable: "AppProductGroup",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppProductGroupItem_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppProductUom",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    UomId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversionRate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProductUom", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppProductUom_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppProductUom_AppUnitOfMeasure_UomId",
                        column: x => x.UomId,
                        principalTable: "AppUnitOfMeasure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionProduct",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    UomId = table.Column<Guid>(type: "uuid", nullable: true),
                    MinQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionProduct", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionProduct_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionProduct_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AppPromotionProduct_AppUnitOfMeasure_UomId",
                        column: x => x.UomId,
                        principalTable: "AppUnitOfMeasure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionProductBundle",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    UomId = table.Column<Guid>(type: "uuid", nullable: true),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionProductBundle", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionProductBundle_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionProductBundle_AppPromotionProgram_PromotionProg~",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AppPromotionProductBundle_AppUnitOfMeasure_UomId",
                        column: x => x.UomId,
                        principalTable: "AppUnitOfMeasure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppCustomer",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CustomerClassId = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    TerritoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesPersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    Address = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppCustomer", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppCustomer_AppCompany_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "AppCompany",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppCustomer_AppCustomerClass_CustomerClassId",
                        column: x => x.CustomerClassId,
                        principalTable: "AppCustomerClass",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppCustomer_AppSalesChannel_SalesChannelId",
                        column: x => x.SalesChannelId,
                        principalTable: "AppSalesChannel",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppCustomer_AppSalesPerson_SalesPersonId",
                        column: x => x.SalesPersonId,
                        principalTable: "AppSalesPerson",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppCustomer_AppTerritory_TerritoryId",
                        column: x => x.TerritoryId,
                        principalTable: "AppTerritory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionBudgetAllocation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionBudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    SalesPersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    AllocatedAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UsedAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionBudgetAllocation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionBudgetAllocation_AppCompany_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "AppCompany",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionBudgetAllocation_AppPromotionBudget_PromotionBu~",
                        column: x => x.PromotionBudgetId,
                        principalTable: "AppPromotionBudget",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AppPromotionBudgetAllocation_AppSalesPerson_SalesPersonId",
                        column: x => x.SalesPersonId,
                        principalTable: "AppSalesPerson",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppProductWarehouse",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: false),
                    QuantityOnHand = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppProductWarehouse", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppProductWarehouse_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppProductWarehouse_AppWarehouse_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "AppWarehouse",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppWarehouseLocation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppWarehouseLocation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppWarehouseLocation_AppWarehouse_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "AppWarehouse",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppCustomerGroupItem",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppCustomerGroupItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppCustomerGroupItem_AppCustomerGroup_CustomerGroupId",
                        column: x => x.CustomerGroupId,
                        principalTable: "AppCustomerGroup",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppCustomerGroupItem_AppCustomer_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "AppCustomer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionFreeItem",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionBreakId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Idx = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    UomId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                    WarehouseLocationId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionFreeItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionFreeItem_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionFreeItem_AppPromotionBreak_PromotionBreakId",
                        column: x => x.PromotionBreakId,
                        principalTable: "AppPromotionBreak",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AppPromotionFreeItem_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionFreeItem_AppUnitOfMeasure_UomId",
                        column: x => x.UomId,
                        principalTable: "AppUnitOfMeasure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionFreeItem_AppWarehouseLocation_WarehouseLocation~",
                        column: x => x.WarehouseLocationId,
                        principalTable: "AppWarehouseLocation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppPromotionFreeItem_AppWarehouse_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "AppWarehouse",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppSalesOrder",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderNo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OrderTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    PromotionChannelId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesPersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    WarehouseLocationId = table.Column<Guid>(type: "uuid", nullable: true),
                    SubTotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DiscountTotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NetTotal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ExtraProperties = table.Column<string>(type: "text", nullable: false),
                    ConcurrencyStamp = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastModificationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LastModifierId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSalesOrder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppSalesOrder_AppCompany_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "AppCompany",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrder_AppCustomer_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "AppCustomer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrder_AppPromotionChannel_PromotionChannelId",
                        column: x => x.PromotionChannelId,
                        principalTable: "AppPromotionChannel",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrder_AppSalesPerson_SalesPersonId",
                        column: x => x.SalesPersonId,
                        principalTable: "AppSalesPerson",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrder_AppWarehouseLocation_WarehouseLocationId",
                        column: x => x.WarehouseLocationId,
                        principalTable: "AppWarehouseLocation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppPromotionApplicationLog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChangeType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    DiscountDelta = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FreeItemDelta = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    RawJson = table.Column<string>(type: "text", nullable: false),
                    CreationTime = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppPromotionApplicationLog", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppPromotionApplicationLog_AppSalesOrder_SalesOrderId",
                        column: x => x.SalesOrderId,
                        principalTable: "AppSalesOrder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppSalesOrderLine",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    Idx = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    UomId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsFreeItem = table.Column<bool>(type: "boolean", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                    WarehouseLocationId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSalesOrderLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderLine_AppProduct_ProductId",
                        column: x => x.ProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderLine_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderLine_AppSalesOrder_SalesOrderId",
                        column: x => x.SalesOrderId,
                        principalTable: "AppSalesOrder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderLine_AppUnitOfMeasure_UomId",
                        column: x => x.UomId,
                        principalTable: "AppUnitOfMeasure",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderLine_AppWarehouseLocation_WarehouseLocationId",
                        column: x => x.WarehouseLocationId,
                        principalTable: "AppWarehouseLocation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderLine_AppWarehouse_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "AppWarehouse",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppSalesOrderDiscount",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromotionBreakId = table.Column<Guid>(type: "uuid", nullable: false),
                    SalesOrderLineId = table.Column<Guid>(type: "uuid", nullable: true),
                    DiscountAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FreeProductId = table.Column<Guid>(type: "uuid", nullable: true),
                    FreeQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    PromotionBudgetId = table.Column<Guid>(type: "uuid", nullable: true),
                    BudgetCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSalesOrderDiscount", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderDiscount_AppProduct_FreeProductId",
                        column: x => x.FreeProductId,
                        principalTable: "AppProduct",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderDiscount_AppPromotionBreak_PromotionBreakId",
                        column: x => x.PromotionBreakId,
                        principalTable: "AppPromotionBreak",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderDiscount_AppPromotionBudget_PromotionBudgetId",
                        column: x => x.PromotionBudgetId,
                        principalTable: "AppPromotionBudget",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderDiscount_AppPromotionProgram_PromotionProgramId",
                        column: x => x.PromotionProgramId,
                        principalTable: "AppPromotionProgram",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderDiscount_AppSalesOrderLine_SalesOrderLineId",
                        column: x => x.SalesOrderLineId,
                        principalTable: "AppSalesOrderLine",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppSalesOrderDiscount_AppSalesOrder_SalesOrderId",
                        column: x => x.SalesOrderId,
                        principalTable: "AppSalesOrder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppCompany_Code",
                table: "AppCompany",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppCompany_TerritoryId",
                table: "AppCompany",
                column: "TerritoryId");

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomer_Code",
                table: "AppCustomer",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomer_CompanyId",
                table: "AppCustomer",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomer_CustomerClassId",
                table: "AppCustomer",
                column: "CustomerClassId");

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomer_SalesChannelId",
                table: "AppCustomer",
                column: "SalesChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomer_SalesPersonId",
                table: "AppCustomer",
                column: "SalesPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomer_TerritoryId",
                table: "AppCustomer",
                column: "TerritoryId");

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomerClass_Code",
                table: "AppCustomerClass",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomerGroup_Code",
                table: "AppCustomerGroup",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomerGroupItem_CustomerGroupId_CustomerId",
                table: "AppCustomerGroupItem",
                columns: new[] { "CustomerGroupId", "CustomerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppCustomerGroupItem_CustomerId",
                table: "AppCustomerGroupItem",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProduct_BaseUomId",
                table: "AppProduct",
                column: "BaseUomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProduct_Code",
                table: "AppProduct",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProduct_ProductClassId",
                table: "AppProduct",
                column: "ProductClassId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProductClass_Code",
                table: "AppProductClass",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProductClass_ParentId",
                table: "AppProductClass",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProductGroup_Code",
                table: "AppProductGroup",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProductGroupItem_ProductGroupId_ProductId",
                table: "AppProductGroupItem",
                columns: new[] { "ProductGroupId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProductGroupItem_ProductId",
                table: "AppProductGroupItem",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProductUom_ProductId_UomId",
                table: "AppProductUom",
                columns: new[] { "ProductId", "UomId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProductUom_UomId",
                table: "AppProductUom",
                column: "UomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppProductWarehouse_ProductId_WarehouseId",
                table: "AppProductWarehouse",
                columns: new[] { "ProductId", "WarehouseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppProductWarehouse_WarehouseId",
                table: "AppProductWarehouse",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionApplicationLog_SalesOrderId",
                table: "AppPromotionApplicationLog",
                column: "SalesOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBreak_PromotionBudgetId",
                table: "AppPromotionBreak",
                column: "PromotionBudgetId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBreak_PromotionProgramId_Idx",
                table: "AppPromotionBreak",
                columns: new[] { "PromotionProgramId", "Idx" });

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBudget_Code",
                table: "AppPromotionBudget",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBudgetAllocation_CompanyId",
                table: "AppPromotionBudgetAllocation",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBudgetAllocation_PromotionBudgetId_CompanyId",
                table: "AppPromotionBudgetAllocation",
                columns: new[] { "PromotionBudgetId", "CompanyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBudgetAllocation_PromotionBudgetId_SalesPersonId",
                table: "AppPromotionBudgetAllocation",
                columns: new[] { "PromotionBudgetId", "SalesPersonId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionBudgetAllocation_SalesPersonId",
                table: "AppPromotionBudgetAllocation",
                column: "SalesPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionChannel_Code",
                table: "AppPromotionChannel",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionComment_PromotionProgramId",
                table: "AppPromotionComment",
                column: "PromotionProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionDimension_Code",
                table: "AppPromotionDimension",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionExclusion_ExcludedPromotionProgramId",
                table: "AppPromotionExclusion",
                column: "ExcludedPromotionProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionExclusion_PromotionProgramId_ExcludedPromotionP~",
                table: "AppPromotionExclusion",
                columns: new[] { "PromotionProgramId", "ExcludedPromotionProgramId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionFreeItem_ProductId",
                table: "AppPromotionFreeItem",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionFreeItem_PromotionBreakId_Idx",
                table: "AppPromotionFreeItem",
                columns: new[] { "PromotionBreakId", "Idx" });

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionFreeItem_PromotionProgramId",
                table: "AppPromotionFreeItem",
                column: "PromotionProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionFreeItem_UomId",
                table: "AppPromotionFreeItem",
                column: "UomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionFreeItem_WarehouseId",
                table: "AppPromotionFreeItem",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionFreeItem_WarehouseLocationId",
                table: "AppPromotionFreeItem",
                column: "WarehouseLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionHistory_PromotionProgramId",
                table: "AppPromotionHistory",
                column: "PromotionProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProduct_ProductId",
                table: "AppPromotionProduct",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProduct_PromotionProgramId_ProductId",
                table: "AppPromotionProduct",
                columns: new[] { "PromotionProgramId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProduct_UomId",
                table: "AppPromotionProduct",
                column: "UomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProductBundle_ProductId",
                table: "AppPromotionProductBundle",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProductBundle_PromotionProgramId_ProductId",
                table: "AppPromotionProductBundle",
                columns: new[] { "PromotionProgramId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProductBundle_UomId",
                table: "AppPromotionProductBundle",
                column: "UomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppPromotionProgram_Code",
                table: "AppPromotionProgram",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesChannel_Code",
                table: "AppSalesChannel",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesChannel_ParentId",
                table: "AppSalesChannel",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_CompanyId",
                table: "AppSalesOrder",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_CustomerId_Status",
                table: "AppSalesOrder",
                columns: new[] { "CustomerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_OrderNo",
                table: "AppSalesOrder",
                column: "OrderNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_PromotionChannelId",
                table: "AppSalesOrder",
                column: "PromotionChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_SalesPersonId",
                table: "AppSalesOrder",
                column: "SalesPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrder_WarehouseLocationId",
                table: "AppSalesOrder",
                column: "WarehouseLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderDiscount_FreeProductId",
                table: "AppSalesOrderDiscount",
                column: "FreeProductId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderDiscount_PromotionBreakId",
                table: "AppSalesOrderDiscount",
                column: "PromotionBreakId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderDiscount_PromotionBudgetId",
                table: "AppSalesOrderDiscount",
                column: "PromotionBudgetId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderDiscount_PromotionProgramId",
                table: "AppSalesOrderDiscount",
                column: "PromotionProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderDiscount_SalesOrderId",
                table: "AppSalesOrderDiscount",
                column: "SalesOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderDiscount_SalesOrderLineId",
                table: "AppSalesOrderDiscount",
                column: "SalesOrderLineId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderLine_ProductId",
                table: "AppSalesOrderLine",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderLine_PromotionProgramId",
                table: "AppSalesOrderLine",
                column: "PromotionProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderLine_SalesOrderId_Idx",
                table: "AppSalesOrderLine",
                columns: new[] { "SalesOrderId", "Idx" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderLine_UomId",
                table: "AppSalesOrderLine",
                column: "UomId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderLine_WarehouseId",
                table: "AppSalesOrderLine",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesOrderLine_WarehouseLocationId",
                table: "AppSalesOrderLine",
                column: "WarehouseLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesPerson_Code",
                table: "AppSalesPerson",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppSalesPerson_CompanyId",
                table: "AppSalesPerson",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_AppTerritory_Code",
                table: "AppTerritory",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppTerritory_ParentId",
                table: "AppTerritory",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_AppUnitOfMeasure_Code",
                table: "AppUnitOfMeasure",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppWarehouse_Code",
                table: "AppWarehouse",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppWarehouse_CompanyId",
                table: "AppWarehouse",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_AppWarehouseLocation_Code",
                table: "AppWarehouseLocation",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppWarehouseLocation_WarehouseId",
                table: "AppWarehouseLocation",
                column: "WarehouseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppCustomerGroupItem");

            migrationBuilder.DropTable(
                name: "AppProductGroupItem");

            migrationBuilder.DropTable(
                name: "AppProductUom");

            migrationBuilder.DropTable(
                name: "AppProductWarehouse");

            migrationBuilder.DropTable(
                name: "AppPromotionApplicationLog");

            migrationBuilder.DropTable(
                name: "AppPromotionBudgetAllocation");

            migrationBuilder.DropTable(
                name: "AppPromotionComment");

            migrationBuilder.DropTable(
                name: "AppPromotionDimension");

            migrationBuilder.DropTable(
                name: "AppPromotionExclusion");

            migrationBuilder.DropTable(
                name: "AppPromotionFreeItem");

            migrationBuilder.DropTable(
                name: "AppPromotionHistory");

            migrationBuilder.DropTable(
                name: "AppPromotionPredicatePreset");

            migrationBuilder.DropTable(
                name: "AppPromotionProduct");

            migrationBuilder.DropTable(
                name: "AppPromotionProductBundle");

            migrationBuilder.DropTable(
                name: "AppSalesOrderDiscount");

            migrationBuilder.DropTable(
                name: "AppCustomerGroup");

            migrationBuilder.DropTable(
                name: "AppProductGroup");

            migrationBuilder.DropTable(
                name: "AppPromotionBreak");

            migrationBuilder.DropTable(
                name: "AppSalesOrderLine");

            migrationBuilder.DropTable(
                name: "AppPromotionBudget");

            migrationBuilder.DropTable(
                name: "AppProduct");

            migrationBuilder.DropTable(
                name: "AppPromotionProgram");

            migrationBuilder.DropTable(
                name: "AppSalesOrder");

            migrationBuilder.DropTable(
                name: "AppProductClass");

            migrationBuilder.DropTable(
                name: "AppUnitOfMeasure");

            migrationBuilder.DropTable(
                name: "AppCustomer");

            migrationBuilder.DropTable(
                name: "AppPromotionChannel");

            migrationBuilder.DropTable(
                name: "AppWarehouseLocation");

            migrationBuilder.DropTable(
                name: "AppCustomerClass");

            migrationBuilder.DropTable(
                name: "AppSalesChannel");

            migrationBuilder.DropTable(
                name: "AppSalesPerson");

            migrationBuilder.DropTable(
                name: "AppWarehouse");

            migrationBuilder.DropTable(
                name: "AppCompany");

            migrationBuilder.DropTable(
                name: "AppTerritory");
        }
    }
}
