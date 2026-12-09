using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using Microsoft.EntityFrameworkCore;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Localization;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class ProductCatalogTests : AbpDemoEntityFrameworkCoreTestBase
{
    private IProductHierarchyAppService Hierarchies => GetRequiredService<IProductHierarchyAppService>();
    private IProductAppService Products => GetRequiredService<IProductAppService>();
    private IUnitOfMeasureAppService Units => GetRequiredService<IUnitOfMeasureAppService>();

    [Fact]
    public async Task Parent_hierarchy_lists_products_from_leaf_descendants()
    {
        await GetRequiredService<IDataSeeder>().SeedAsync();
        var root = await Hierarchies.CreateAsync(new() { Code = "TROOT" + Guid.NewGuid().ToString("N")[..6], Name = "Nút cha thử" });
        var leaf = await Hierarchies.CreateAsync(new() { Code = "TLEAF" + Guid.NewGuid().ToString("N")[..6], Name = "Nút lá thử", ParentId = root.Id });
        var product = await CreateProductAsync(leaf.Id);

        var tree = await Hierarchies.GetTreeAsync();
        Assert.Equal(1, tree.Single(x => x.Id == root.Id).ProductCount);
        var rows = await Hierarchies.GetProductsAsync(root.Id, new() { MaxResultCount = 20 });
        Assert.Equal(product.Id, Assert.Single(rows.Items).Id);
    }

    [Fact]
    public async Task Product_validates_conversions_locks_base_unit_and_blocks_referenced_deletes()
    {
        await GetRequiredService<IDataSeeder>().SeedAsync();
        var lookups = await Products.GetLookupsAsync();
        var classId = lookups.ProductClasses.First().Id!.Value;
        var root = await Hierarchies.CreateAsync(new() { Code = "TROOT" + Guid.NewGuid().ToString("N")[..6], Name = "Nút thử" });
        var hierarchyId = root.Id;
        var bottle = lookups.Units.First(x => x.Code == "CHAI").Id!.Value;
        var caseUom = lookups.Units.First(x => x.Code == "THUNG").Id!.Value;
        var code = "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var product = await Products.CreateAsync(new()
        {
            Code = code, Name = "Sản phẩm kiểm thử", ProductClassId = classId, ProductHierarchyId = hierarchyId,
            BaseUomId = bottle, SalesUomId = bottle, PurchaseUomId = caseUom,
            Uoms = [new() { UomId = bottle, ConversionRate = 1 }, new() { UomId = caseUom, ConversionRate = 24 }]
        });
        Assert.Equal(code, product.Code);
        Assert.Equal(24m, product.Uoms!.Single(x => x.UomId == caseUom).ConversionRate);

        await RefusedAsync(CatalogErrorCodes.ProductBaseUomLocked, () => Products.UpdateAsync(product.Id, new()
        {
            Code = product.Code, Name = product.Name, ProductClassId = classId, ProductHierarchyId = hierarchyId,
            BaseUomId = caseUom, SalesUomId = bottle, PurchaseUomId = caseUom,
            Uoms = [new() { UomId = bottle, ConversionRate = 1 }, new() { UomId = caseUom, ConversionRate = 24 }]
        }));
        await RefusedAsync(CatalogErrorCodes.InUse, () => Units.DeleteAsync(caseUom));
        await Products.DeleteAsync(product.Id);
    }

    [Fact]
    public async Task Product_delete_reports_stock_usage_and_deletes_an_unreferenced_product()
    {
        using var culture = CultureHelper.Use("vi");
        await GetRequiredService<IDataSeeder>().SeedAsync();
        var stockProduct = Assert.Single((await Products.GetListAsync(new() { Search = "SP001", MaxResultCount = 20 })).Items);

        var error = await RefusedAsync(CatalogErrorCodes.InUse, () => Products.DeleteAsync(stockProduct.Id));
        Assert.Contains("kho", (string)error.Data["Usage"]!, StringComparison.OrdinalIgnoreCase);

        var hierarchy = await NewHierarchyAsync();
        var lookups = await Products.GetLookupsAsync();
        var product = await Products.CreateAsync(NewProduct(lookups, hierarchy.Id, Unit(lookups, "CHAI")));
        await Products.DeleteAsync(product.Id);
        Assert.DoesNotContain((await Products.GetListAsync(new() { Search = product.Code, MaxResultCount = 20 })).Items, x => x.Id == product.Id);
    }

    [Fact]
    public async Task Product_requires_a_hierarchy_and_a_non_negative_reference_price()
    {
        var lookups = await Products.GetLookupsAsync();
        var bottle = Unit(lookups, "CHAI");
        var missingHierarchy = NewProduct(lookups, null, bottle);
        await RefusedAsync(CatalogErrorCodes.ProductHierarchyRequired, () => Products.CreateAsync(missingHierarchy));

        var hierarchy = await NewHierarchyAsync();
        var negativePrice = NewProduct(lookups, hierarchy.Id, bottle);
        negativePrice.SalesPrice = -1;
        await RefusedAsync(CatalogErrorCodes.ProductPriceInvalid, () => Products.CreateAsync(negativePrice));
    }

    [Fact]
    public async Task Product_hierarchy_delete_blocks_children_products_and_promotion_rules()
    {
        var parent = await NewHierarchyAsync();
        var child = await NewHierarchyAsync(parent.Id);
        await RefusedAsync(CatalogErrorCodes.InUse, () => Hierarchies.DeleteAsync(parent.Id));

        var lookups = await Products.GetLookupsAsync();
        var usedByProduct = await NewHierarchyAsync();
        await Products.CreateAsync(NewProduct(lookups, usedByProduct.Id, Unit(lookups, "CHAI")));
        await RefusedAsync(CatalogErrorCodes.InUse, () => Hierarchies.DeleteAsync(usedByProduct.Id));

        var usedByPromotion = await NewHierarchyAsync();
        await AddHierarchyPromotionAsync(usedByPromotion);
        await RefusedAsync(CatalogErrorCodes.InUse, () => Hierarchies.DeleteAsync(usedByPromotion.Id));

        var unused = await NewHierarchyAsync();
        await Hierarchies.DeleteAsync(unused.Id);
        Assert.DoesNotContain(await Hierarchies.GetTreeAsync(), x => x.Id == unused.Id);
    }

    [Fact]
    public async Task Product_hierarchy_limits_depth_and_locks_code_and_parent()
    {
        var root = await NewHierarchyAsync();
        var current = root;
        for (var level = 2; level <= 6; level++)
            current = await NewHierarchyAsync(current.Id);

        await RefusedAsync(CatalogErrorCodes.HierarchyDepth, () => Hierarchies.CreateAsync(new()
        {
            Code = Code("TDEPTH"), Name = "Cấp quá sâu", ParentId = current.Id
        }));

        var renamed = await Hierarchies.UpdateAsync(current.Id, new()
        {
            Code = Code("TCHANGED"), Name = "Đổi tên", ParentId = current.ParentId, SortOrder = 5
        });
        Assert.Equal(current.Code, renamed.Code);
        await RefusedAsync(CatalogErrorCodes.HierarchyParent, () => Hierarchies.UpdateAsync(current.Id, new()
        {
            Code = current.Code, Name = renamed.Name, ParentId = root.Id, SortOrder = renamed.SortOrder
        }));
    }

    [Fact]
    public async Task Unit_of_measure_delete_blocks_base_sales_purchase_and_conversion_usage()
    {
        var lookups = await Products.GetLookupsAsync();
        var hierarchy = await NewHierarchyAsync();
        var baseUom = await Units.CreateAsync(new() { Code = Code("TBASE"), Name = "Đơn vị gốc" });
        var salesUom = await Units.CreateAsync(new() { Code = Code("TSALE"), Name = "Đơn vị bán" });
        var purchaseUom = await Units.CreateAsync(new() { Code = Code("TPUR"), Name = "Đơn vị mua" });
        var conversionUom = await Units.CreateAsync(new() { Code = Code("TCONV"), Name = "Đơn vị quy đổi" });

        await Products.CreateAsync(NewProduct(lookups, hierarchy.Id, baseUom.Id));
        await Products.CreateAsync(NewProduct(lookups, hierarchy.Id, baseUom.Id, salesUom.Id));
        await Products.CreateAsync(NewProduct(lookups, hierarchy.Id, baseUom.Id, purchase: purchaseUom.Id));
        await Products.CreateAsync(NewProduct(lookups, hierarchy.Id, baseUom.Id, conversion: conversionUom.Id));

        await RefusedAsync(CatalogErrorCodes.InUse, () => Units.DeleteAsync(baseUom.Id));
        await RefusedAsync(CatalogErrorCodes.InUse, () => Units.DeleteAsync(salesUom.Id));
        await RefusedAsync(CatalogErrorCodes.InUse, () => Units.DeleteAsync(purchaseUom.Id));
        await RefusedAsync(CatalogErrorCodes.InUse, () => Units.DeleteAsync(conversionUom.Id));

        var unused = await Units.CreateAsync(new() { Code = Code("TFREE"), Name = "Đơn vị trống" });
        await Units.DeleteAsync(unused.Id);
        Assert.DoesNotContain((await Units.GetListAsync(new() { Search = unused.Code, MaxResultCount = 20 })).Items, x => x.Id == unused.Id);
    }

    [Fact]
    public async Task Product_conversion_rejects_used_rows_missing_units_and_invalid_rates()
    {
        var lookups = await Products.GetLookupsAsync();
        var hierarchy = await NewHierarchyAsync();
        var bottle = Unit(lookups, "CHAI");
        var caseUom = Unit(lookups, "THUNG");
        var product = await Products.CreateAsync(NewProduct(lookups, hierarchy.Id, bottle, caseUom, caseUom));
        await AddGiftAsync(product.Id, caseUom);

        var withoutCase = InputOf(product);
        withoutCase.SalesUomId = bottle;
        withoutCase.PurchaseUomId = bottle;
        withoutCase.Uoms = [new() { UomId = bottle, ConversionRate = 1 }];
        await RefusedAsync(CatalogErrorCodes.InUse, () => Products.UpdateAsync(product.Id, withoutCase));

        var missingSalesConversion = InputOf(product);
        missingSalesConversion.Uoms = [new() { UomId = bottle, ConversionRate = 1 }];
        await RefusedAsync(CatalogErrorCodes.ConversionMissing, () => Products.UpdateAsync(product.Id, missingSalesConversion));

        var zeroRate = NewProduct(lookups, hierarchy.Id, bottle, caseUom, caseUom);
        zeroRate.Uoms.Single(x => x.UomId == caseUom).ConversionRate = 0;
        await RefusedAsync(CatalogErrorCodes.ConversionRate, () => Products.CreateAsync(zeroRate));

        var tooPreciseRate = NewProduct(lookups, hierarchy.Id, bottle, caseUom, caseUom);
        tooPreciseRate.Uoms.Single(x => x.UomId == caseUom).ConversionRate = 1.00001m;
        await RefusedAsync(CatalogErrorCodes.ConversionRate, () => Products.CreateAsync(tooPreciseRate));
    }

    private static async Task<BusinessException> RefusedAsync(string code, Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<BusinessException>(action);
        Assert.Equal(code, error.Code);
        return error;
    }

    private async Task<ProductDto> CreateProductAsync(Guid hierarchyId)
    {
        var lookups = await Products.GetLookupsAsync();
        var bottle = lookups.Units.First(x => x.Code == "CHAI").Id!.Value;
        return await Products.CreateAsync(new()
        {
            Code = "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), Name = "Sản phẩm nút lá",
            ProductClassId = lookups.ProductClasses.First().Id!.Value, ProductHierarchyId = hierarchyId,
            BaseUomId = bottle, SalesUomId = bottle, PurchaseUomId = bottle,
            Uoms = [new() { UomId = bottle, ConversionRate = 1 }]
        });
    }

    private Task<ProductHierarchyDto> NewHierarchyAsync(Guid? parentId = null) => Hierarchies.CreateAsync(new()
    {
        Code = Code("TH"), Name = "Nút kiểm thử", ParentId = parentId
    });

    private static Guid Unit(ProductLookupsDto lookups, string code) => lookups.Units.Single(x => x.Code == code).Id!.Value;

    private static string Code(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static SaveProductDto NewProduct(ProductLookupsDto lookups, Guid? hierarchyId, Guid baseUom, Guid? sales = null,
        Guid? purchase = null, Guid? conversion = null)
    {
        sales ??= baseUom;
        purchase ??= baseUom;
        var units = new Guid?[] { baseUom, sales.Value, purchase.Value, conversion }.Where(x => x.HasValue).Select(x => x.Value).Distinct().ToList();
        return new()
        {
            Code = Code("TP"), Name = "Sản phẩm kiểm thử", ProductClassId = lookups.ProductClasses.First().Id!.Value,
            ProductHierarchyId = hierarchyId, BaseUomId = baseUom, SalesUomId = sales, PurchaseUomId = purchase,
            Uoms = units.Select(x => new SaveProductUomDto { UomId = x, ConversionRate = x == baseUom ? 1 : 24 }).ToList()
        };
    }

    private static SaveProductDto InputOf(ProductDto product) => new()
    {
        Code = product.Code, Name = product.Name, ProductClassId = product.ProductClassId,
        ProductHierarchyId = product.ProductHierarchyId, BaseUomId = product.BaseUomId,
        SalesUomId = product.SalesUomId ?? product.BaseUomId, PurchaseUomId = product.PurchaseUomId ?? product.BaseUomId,
        SalesPrice = product.SalesPrice, IsActive = product.IsActive,
        Uoms = product.Uoms!.Select(x => new SaveProductUomDto { UomId = x.UomId, ConversionRate = x.ConversionRate }).ToList()
    };

    private Task AddHierarchyPromotionAsync(ProductHierarchyDto hierarchy) => WithUnitOfWorkAsync(async () =>
    {
        var program = new PromotionProgram(Guid.NewGuid())
        {
            Code = Code("THPROMO"), Description = "CTKM kiểm thử", PromotionType = PromotionType.L,
            PromoBy = PromoBy.P, BreakBy = BreakBy.A, FromDate = new DateOnly(2026, 12, 1)
        };
        await GetRequiredService<IRepository<PromotionProgram, Guid>>().InsertAsync(program);
        var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
        db.Entry(program).Property(x => x.RuleTreeJson).CurrentValue = JsonSerializer.Serialize(new RuleTree(PromotionRules.Version,
            new RuleNode("PREDICATE", Dimension: "PRODUCT_HIERARCHY", Operator: "IN", Values: [new(Code: hierarchy.Code)])), PromotionRules.Json);
        await db.SaveChangesAsync();
    });

    private Task AddGiftAsync(Guid productId, Guid uomId) => WithUnitOfWorkAsync(async () =>
    {
        var program = new PromotionProgram(Guid.NewGuid())
        {
            Code = Code("TGIFT"), Description = "Quà kiểm thử", PromotionType = PromotionType.G,
            PromoBy = PromoBy.Q, BreakBy = BreakBy.A, FromDate = new DateOnly(2026, 12, 1)
        };
        program.Complete();
        await GetRequiredService<IRepository<PromotionProgram, Guid>>().InsertAsync(program);
        var tier = await GetRequiredService<IRepository<PromotionBreak, Guid>>().InsertAsync(new(Guid.NewGuid())
        {
            PromotionProgramId = program.Id, Idx = 1, Description = "Mức 1", BreakValue = 1, Discount = 1
        });
        await GetRequiredService<IRepository<PromotionFreeItem, Guid>>().InsertAsync(new(Guid.NewGuid())
        {
            PromotionProgramId = program.Id, PromotionBreakId = tier.Id, Idx = 1, ProductId = productId, UomId = uomId, Quantity = 1
        });
    });
}
