using AbpDemo.Catalog;
using AbpDemo.Numbering;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Volo.Abp.Domain.Entities;
using Volo.Abp.EntityFrameworkCore.Modeling;

namespace AbpDemo.EntityFrameworkCore;

internal static class PromotionModelConfiguration
{
    public static void ConfigurePromotions(this ModelBuilder builder)
    {
        Table<NumberingSequence>(builder, "NumberingSequence", b =>
        {
            b.Property(x => x.Code).HasMaxLength(NumberingFormat.MaxCodeLength).IsRequired();
            b.Property(x => x.Name).HasMaxLength(NumberingFormat.MaxNameLength).IsRequired();
            b.Property(x => x.Template).HasMaxLength(NumberingFormat.MaxTemplateLength).IsRequired();
            b.Property(x => x.Reset).HasConversion<string>().HasMaxLength(8);
            b.HasIndex(x => x.Code).IsUnique();
        });

        Table<NumberingCounter>(builder, "NumberingCounter", b =>
        {
            b.Property(x => x.ScopeKey).HasMaxLength(64).IsRequired();
            b.Property(x => x.PeriodKey).HasMaxLength(8).IsRequired();
            b.HasIndex(x => new { x.NumberingSequenceId, x.ScopeKey, x.PeriodKey }).IsUnique();
            b.HasOne<NumberingSequence>().WithMany().HasForeignKey(x => x.NumberingSequenceId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<OrderType>(builder, "OrderType", b =>
        {
            b.HasOne<NumberingSequence>().WithMany().HasForeignKey(x => x.NumberingSequenceId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.Code).HasMaxLength(OrderType.MaxCodeLength).IsRequired();
            b.Property(x => x.Name).HasMaxLength(OrderType.MaxNameLength).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            // Cơ sở dữ liệu không cho phép hai loại đơn cùng làm mặc định.
            b.HasIndex(x => x.IsDefault).IsUnique().HasFilter("\"IsDefault\" = TRUE");
        });

        Table<UnitOfMeasure>(builder, "UnitOfMeasure", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        Table<ProductHierarchy>(builder, "ProductHierarchy", b =>
        {
            b.Property(x => x.Code).HasMaxLength(ProductHierarchy.MaxCodeLength).IsRequired();
            b.Property(x => x.Name).HasMaxLength(ProductHierarchy.MaxNameLength).IsRequired();
            b.Property(x => x.Name2).HasMaxLength(ProductHierarchy.MaxNameLength);
            b.HasIndex(x => x.Code).IsUnique();
            b.HasIndex(x => x.ParentId);
            b.HasOne<ProductHierarchy>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<ProductClass>(builder, "ProductClass", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<ProductClass>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<Product>(builder, "Product", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<ProductClass>().WithMany().HasForeignKey(x => x.ProductClassId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ProductHierarchy>().WithMany().HasForeignKey(x => x.ProductHierarchyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.BaseUomId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.SalesUomId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.PurchaseUomId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.SalesPrice).HasPrecision(18, 2);
        });

        Table<ProductUom>(builder, "ProductUom", b =>
        {
            b.HasIndex(x => new { x.ProductId, x.UomId }).IsUnique();
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.ConversionRate).HasPrecision(18, 4);
        });

        Table<ProductGroup>(builder, "ProductGroup", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        Table<ProductGroupItem>(builder, "ProductGroupItem", b =>
        {
            b.HasIndex(x => new { x.ProductGroupId, x.ProductId }).IsUnique();
            b.HasOne<ProductGroup>().WithMany().HasForeignKey(x => x.ProductGroupId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<Territory>(builder, "Territory", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<Territory>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<SalesChannel>(builder, "SalesChannel", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<SalesChannel>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<PromotionChannel>(builder, "PromotionChannel", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        Table<Company>(builder, "Company", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<Territory>().WithMany().HasForeignKey(x => x.TerritoryId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<SalesPerson>(builder, "SalesPerson", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<CustomerClass>(builder, "CustomerClass", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        Table<Customer>(builder, "Customer", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<CustomerClass>().WithMany().HasForeignKey(x => x.CustomerClassId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SalesChannel>().WithMany().HasForeignKey(x => x.SalesChannelId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Territory>().WithMany().HasForeignKey(x => x.TerritoryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SalesPerson>().WithMany().HasForeignKey(x => x.SalesPersonId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.Address).HasMaxLength(512);
        });

        Table<CustomerGroup>(builder, "CustomerGroup", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        Table<CustomerGroupItem>(builder, "CustomerGroupItem", b =>
        {
            b.HasIndex(x => new { x.CustomerGroupId, x.CustomerId }).IsUnique();
            b.HasOne<CustomerGroup>().WithMany().HasForeignKey(x => x.CustomerGroupId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<Warehouse>(builder, "Warehouse", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<WarehouseLocation>(builder, "WarehouseLocation", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(255).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<ProductWarehouse>(builder, "ProductWarehouse", b =>
        {
            b.HasIndex(x => new { x.ProductId, x.WarehouseId }).IsUnique();
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.QuantityOnHand).HasPrecision(18, 4);
            b.Property(x => x.QuantityOnHand).IsConcurrencyToken();
        });

        Table<PromotionProgram>(builder, "PromotionProgram", b =>
        {
            b.Property(x => x.SubmissionNo).HasDefaultValue(0);
            b.Property(x => x.SubmittedByName).HasMaxLength(256);
            b.Property(x => x.Code).HasMaxLength(32);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Description).HasMaxLength(255);
            b.Property(x => x.ApplyFor).HasMaxLength(8);
            b.Property(x => x.ExclusivityGroupCode).HasMaxLength(64);
            b.Property(x => x.RuleTreeVersion).HasMaxLength(16);
            b.Property(x => x.RuleHash).HasMaxLength(64);
            b.Property(x => x.RuleTreeJson).IsRequired();
            b.Property(x => x.SuggestionThresholdValue).HasPrecision(18, 4);
            b.Property(x => x.PromotionType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.PromoBy).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.BreakBy).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SelectionMode).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SuggestionThresholdType).HasConversion<string>().HasMaxLength(24);
        });

        Table<PromotionBreak>(builder, "PromotionBreak", b =>
        {
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.PromotionProgramId, x.Idx });
            b.Property(x => x.Description).HasMaxLength(500);
            b.Property(x => x.BreakValue).HasPrecision(18, 4);
            b.Property(x => x.Discount).HasPrecision(18, 2);
            b.Property(x => x.UpperLimit).HasPrecision(18, 2);
            b.HasOne<PromotionBudget>().WithMany().HasForeignKey(x => x.PromotionBudgetId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.SuggestedThresholdType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SuggestedThresholdValue).HasPrecision(18, 4);
        });

        Table<PromotionFreeItem>(builder, "PromotionFreeItem", b =>
        {
            b.HasOne<PromotionBreak>().WithMany().HasForeignKey(x => x.PromotionBreakId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.PromotionBreakId, x.Idx });
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.WarehouseLocationId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<PromotionExclusion>(builder, "PromotionExclusion", b =>
        {
            b.HasIndex(x => new { x.PromotionProgramId, x.ExcludedPromotionProgramId }).IsUnique();
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.ExcludedPromotionProgramId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<PromotionProduct>(builder, "PromotionProduct", b =>
        {
            b.HasIndex(x => new { x.PromotionProgramId, x.ProductId });
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.MinQuantity).HasPrecision(18, 4);
        });

        Table<PromotionProductBundle>(builder, "PromotionProductBundle", b =>
        {
            b.HasIndex(x => new { x.PromotionProgramId, x.ProductId });
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
        });

        Table<PromotionDimension>(builder, "PromotionDimension", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.DimensionType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.ProductBasedType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SupportedOperators).IsRequired();
            b.Property(x => x.AllowedPromotionTypes).IsRequired();
        });

        Table<PromotionPredicatePreset>(builder, "PromotionPredicatePreset", b =>
        {
            b.Property(x => x.Name).HasMaxLength(128);
            b.Property(x => x.Description).HasMaxLength(500);
            b.Property(x => x.PromotionType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.RuleTreeJson).IsRequired();
        });

        Table<PromotionBudget>(builder, "PromotionBudget", b =>
        {
            b.Property(x => x.Code).HasMaxLength(32);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Description).HasMaxLength(255);
            b.Property(x => x.AllocateTo).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.ApplyFor).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.TotalBudget).HasPrecision(18, 4);
            b.Property(x => x.AllocatedBudget).HasPrecision(18, 4);
            b.Property(x => x.UsedBudget).HasPrecision(18, 4);
            b.Property(x => x.RemainingBudget).HasPrecision(18, 4);
            b.Property(x => x.UsedBudget).IsConcurrencyToken();
            b.Property(x => x.ConcurrencyStamp).HasDefaultValue("00000000000000000000000000000000");
        });

        Table<PromotionBudgetAllocation>(builder, "PromotionBudgetAllocation", b =>
        {
            b.HasIndex(x => new { x.PromotionBudgetId, x.CompanyId }).IsUnique();
            b.HasIndex(x => new { x.PromotionBudgetId, x.SalesPersonId }).IsUnique();
            b.HasOne<PromotionBudget>().WithMany().HasForeignKey(x => x.PromotionBudgetId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SalesPerson>().WithMany().HasForeignKey(x => x.SalesPersonId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.AllocatedAmount).HasPrecision(18, 4);
            b.Property(x => x.UsedAmount).HasPrecision(18, 4);
            b.Property(x => x.UsedAmount).IsConcurrencyToken();
        });

        Table<PromotionComment>(builder, "PromotionComment", b =>
        {
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Cascade);
            b.Property(x => x.Text).HasMaxLength(2000);
        });

        Table<PromotionApprovalLevel>(builder, "PromotionApprovalLevel", b =>
        {
            b.HasIndex(x => x.Order).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128);
            b.Property(x => x.RoleName).HasMaxLength(256);
        });

        Table<PromotionApprovalStep>(builder, "PromotionApprovalStep", b =>
        {
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.ProgramId, x.SubmissionNo, x.Order }).IsUnique();
            b.Property(x => x.LevelName).HasMaxLength(128);
            b.Property(x => x.RoleName).HasMaxLength(256);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SubmittedByName).HasMaxLength(256);
            b.Property(x => x.DecidedByName).HasMaxLength(256);
            b.Property(x => x.Comment).HasMaxLength(500);
        });

        Table<PromotionImage>(builder, "PromotionImage", b =>
        {
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.ProgramId, x.SortOrder }).IsUnique();
            b.Property(x => x.FileName).HasMaxLength(255);
            b.Property(x => x.ContentType).HasMaxLength(32);
            b.Property(x => x.BlobName).HasMaxLength(64);
        });

        Table<PromotionHistory>(builder, "PromotionHistory", b =>
        {
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Cascade);
            b.Property(x => x.Action).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Note).HasMaxLength(500);
            b.Property(x => x.ApprovalLevelName).HasMaxLength(128);
        });

        Table<SalesOrder>(builder, "SalesOrder", b =>
        {
            b.Property(x => x.OrderNo).HasMaxLength(NumberingFormat.MaxNumberLength);
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasIndex(x => new { x.CustomerId, x.Status });
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OrderType>().WithMany().HasForeignKey(x => x.OrderTypeId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PromotionChannel>().WithMany().HasForeignKey(x => x.PromotionChannelId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SalesPerson>().WithMany().HasForeignKey(x => x.SalesPersonId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.WarehouseLocationId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.SubTotal).HasPrecision(18, 2);
            b.Property(x => x.DiscountTotal).HasPrecision(18, 2);
            b.Property(x => x.NetTotal).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Note).HasMaxLength(2000);
        });

        Table<SalesOrderLine>(builder, "SalesOrderLine", b =>
        {
            b.HasOne<SalesOrder>().WithMany().HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.SalesOrderId, x.Idx }).IsUnique();
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitPrice).HasPrecision(18, 2);
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<WarehouseLocation>().WithMany().HasForeignKey(x => x.WarehouseLocationId).OnDelete(DeleteBehavior.Restrict);
        });

        Table<SalesOrderDiscount>(builder, "SalesOrderDiscount", b =>
        {
            b.HasOne<SalesOrder>().WithMany().HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PromotionProgram>().WithMany().HasForeignKey(x => x.PromotionProgramId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PromotionBreak>().WithMany().HasForeignKey(x => x.PromotionBreakId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SalesOrderLine>().WithMany().HasForeignKey(x => x.SalesOrderLineId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.FreeProductId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.FreeQuantity).HasPrecision(18, 4);
            b.HasOne<PromotionBudget>().WithMany().HasForeignKey(x => x.PromotionBudgetId).OnDelete(DeleteBehavior.Restrict);
            b.Property(x => x.BudgetCost).HasPrecision(18, 4);
            b.Property(x => x.Description).HasMaxLength(500);
        });

        Table<PromotionApplicationLog>(builder, "PromotionApplicationLog", b =>
        {
            b.HasOne<SalesOrder>().WithMany().HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
            b.Property(x => x.ChangeType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.DiscountDelta).HasPrecision(18, 2);
            b.Property(x => x.FreeItemDelta).HasPrecision(18, 4);
            b.Property(x => x.RawJson).IsRequired();
        });
    }

    private static void Table<TEntity>(ModelBuilder builder, string name, System.Action<EntityTypeBuilder<TEntity>> configure)
        where TEntity : class, IEntity
    {
        builder.Entity<TEntity>(entity =>
        {
            entity.ToTable(AbpDemoConsts.DbTablePrefix + name, AbpDemoConsts.DbSchema);
            entity.ConfigureByConvention();
            configure(entity);
        });
    }
}
