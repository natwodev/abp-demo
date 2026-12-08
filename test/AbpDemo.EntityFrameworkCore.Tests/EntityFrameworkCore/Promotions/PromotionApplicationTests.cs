using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Localization;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public partial class PromotionApplicationTests : AbpDemoEntityFrameworkCoreTestBase
{
    private readonly IPromotionAppService promotions;
    private readonly IPromotionLookupAppService lookups;
    private readonly ISalesOrderAppService orders;

    public PromotionApplicationTests()
    {
        promotions = GetRequiredService<IPromotionAppService>();
        lookups = GetRequiredService<IPromotionLookupAppService>();
        orders = GetRequiredService<ISalesOrderAppService>();
    }

    [Fact]
    public async Task Seed_reruns_and_the_promotion_builder_supports_the_full_lifecycle()
    {
        await GetRequiredService<IDataSeeder>().SeedAsync();
        var seeded = await promotions.GetListAsync(new());
        Assert.Equal(5, seeded.TotalCount);
        Assert.Equal(20, (await lookups.GetProductsAsync()).Count);
        Assert.Equal(15, (await lookups.GetCustomersAsync()).Count);
        Assert.Equal(15, (await lookups.GetDimensionsAsync(PromotionType.L)).Count);
        Assert.Equal(2, (await promotions.GetPresetsAsync()).Count);

        await GetRequiredService<IPromotionApprovalSetupAppService>().UpdateLevelsAsync(new([]));
        var draft = await promotions.GetNewAsync();
        draft.Code = "  w1-test  ";
        draft.Description = "Chương trình kiểm tra";
        draft.Breaks = [new() { Description = "Bậc một", BreakValue = 100, Discount = 10 }];
        var created = await promotions.CreateAsync(draft);
        Assert.Equal("W1-TEST", created.Code);
        Assert.NotEmpty(created.RuleHash);

        created.Breaks[0].Discount = 20;
        var oldStamp = created.ConcurrencyStamp!;
        var updated = await promotions.UpdateAsync(created.Id, created);
        Assert.NotEqual(oldStamp, updated.ConcurrencyStamp);
        Assert.Equal(20, Assert.Single(updated.Breaks).Discount);
        await Assert.ThrowsAsync<AbpDbConcurrencyException>(() =>
            promotions.CompleteAsync(created.Id, new(oldStamp)));

        var completed = await promotions.CompleteAsync(updated.Id, new(updated.ConcurrencyStamp!));
        Assert.Equal(PromotionStatus.Completed, completed.Status);
        Assert.Equal(1, completed.DocStatus);
        Assert.Equal("Đã kiểm tra", (await promotions.AddCommentAsync(completed.Id, new("Đã kiểm tra"))).Text);
        Assert.Single(await promotions.GetCommentsAsync(completed.Id));

        var copy = await promotions.GetDuplicateAsync(completed.Id);
        Assert.Equal(Guid.Empty, copy.Id);
        Assert.Equal("", copy.Code);
        Assert.Equal(completed.RuleTreeJson, copy.RuleTreeJson);
        copy.Code = "W1-COPY";
        var duplicate = await promotions.CreateAsync(copy);
        Assert.Equal(PromotionAction.Duplicated, Assert.Single(await promotions.GetHistoryAsync(duplicate.Id)).Action);
        await promotions.DeleteAsync(duplicate.Id, duplicate.ConcurrencyStamp!);

        var cancelled = await promotions.CancelAsync(completed.Id, new(completed.ConcurrencyStamp!));
        Assert.Equal(2, cancelled.DocStatus);
        Assert.Equal(4, (await promotions.GetHistoryAsync(cancelled.Id)).Count);
    }

    [Fact]
    public async Task Simulation_is_read_only_and_cancellation_reverses_the_exact_budget_and_stock_movement()
    {
        var customer = Assert.Single(await lookups.GetCustomersAsync("KH001"));
        var product = Assert.Single(await lookups.GetProductsAsync("SP001"));
        var units = await lookups.GetUnitsAsync(product.Id);
        var cases = Assert.Single(units, x => x.Code == "THUNG");
        var input = new SalesOrderInput
        {
            CustomerId = customer.Id!.Value, OrderDate = new DateOnly(2026, 12, 7), IncludeOpen = true,
            Lines = [new() { ProductId = product.Id!.Value, UomId = cases.Id!.Value, Quantity = 5 }]
        };
        var initial = await ResourcesAsync();

        var preview = await orders.SimulateAsync(input);
        Assert.Equal(1_200_000, preview.SubTotal);
        Assert.Equal(150_000, preview.DiscountTotal);
        Assert.Equal(6, Assert.Single(preview.Lines, x => x.IsFreeItem).Quantity);
        // V14: chương trình đã hết hạn so với ngày đơn không còn nằm trong «CTKM bị loại».
        Assert.DoesNotContain(preview.Rejected, x => x.Reason == PromotionReason.Expired || x.Code == "KM-HET-HAN");
        Assert.Equal(initial, await ResourcesAsync());
        Assert.Equal(0, (await orders.GetListAsync(new())).TotalCount);

        var saved = await orders.CreateAsync(input);
        var id = saved.Header.Id;
        Assert.Equal(1_050_000, saved.Header.NetTotal);
        Assert.Equal(PromotionChangeType.Apply, Assert.Single(saved.Logs).ChangeType);
        var after = await ResourcesAsync();
        Assert.Equal(initial.Stock - 6, after.Stock);
        Assert.Equal(initial.Budget - 30_000, after.Budget);
        Assert.Equal(initial.Allocation + 30_000, after.Allocation);
        Assert.Equal(id, Assert.Single((await orders.GetListAsync(new() { Search = "KH001" })).Items).Id);

        Assert.Equal(SalesOrderStatus.Cancelled, (await orders.CancelAsync(id)).Header.Status);
        Assert.Equal(initial, await ResourcesAsync());
        Assert.Equal(SalesOrderStatus.Cancelled, (await orders.CancelAsync(id)).Header.Status);
        Assert.Equal(initial, await ResourcesAsync());

        input.OrderDate = new DateOnly(2027, 3, 1);
        var draft = await promotions.CreateAsync(new()
        {
            Code = "W1-OPEN", Description = "Chương trình mở", FromDate = input.OrderDate,
            Breaks = [new() { Description = "Mức thử", BreakValue = 1, Discount = 1 }]
        });
        Assert.Equal(draft.Id, Assert.Single((await orders.SimulateAsync(input)).Applied).ProgramId);
        var savedOutsideCampaign = await orders.CreateAsync(input);
        Assert.Equal(0, savedOutsideCampaign.Header.DiscountTotal);
        Assert.Equal(PromotionChangeType.NoOp, Assert.Single(savedOutsideCampaign.Logs).ChangeType);
    }

    [Theory]
    [InlineData("vi", "Chọn ít nhất một giá trị hợp lệ.")]
    [InlineData("en", "Select at least one valid value.")]
    public async Task Rule_validation_returns_the_node_path_separately_from_the_message(string language, string message)
    {
        using var culture = CultureHelper.Use(language);
        const string json = """
            {"version":"1.0","root":{"type":"ALL","children":[{"type":"PREDICATE","dimension":"CUSTOMER","operator":"IN","values":[]}]}}
            """;
        var result = await promotions.ValidateRuleAsync(new(PromotionType.D, json));

        Assert.False(result.IsValid);
        var issue = Assert.Single(result.Issues);
        Assert.Equal("$.root.children[0]", issue.Path);
        Assert.Equal(message, issue.Message);
    }

    [Fact]
    public async Task Case_promotion_keeps_both_gift_units_and_saves_only_real_benefits()
    {
        using var culture = CultureHelper.Use("vi");
        var customer = Assert.Single(await lookups.GetCustomersAsync("KH007"));
        var product = Assert.Single(await lookups.GetProductsAsync("SP001"));
        var units = await lookups.GetUnitsAsync(product.Id);
        var cases = Assert.Single(units, x => x.Code == "THUNG");
        var sampleId = Assert.Single((await promotions.GetListAsync(new() { Search = "TET27-THUNG" })).Items).Id;
        var sample = await promotions.GetAsync(sampleId);
        Assert.Equal(new[] { "CHAI", "THUNG" }, sample.Breaks
            .Select(tier => Assert.Single(units, unit => unit.Id == Assert.Single(tier.FreeItems).UomId).Code));

        await WithUnitOfWorkAsync(async () =>
        {
            var budget = await GetRequiredService<IRepository<PromotionBudget, Guid>>().GetAsync(x => x.Code == "NS-QUA");
            var tiers = GetRequiredService<IRepository<PromotionBreak, Guid>>();
            foreach (var tier in await tiers.GetListAsync(x => x.PromotionProgramId == sampleId))
            {
                tier.PromotionBudgetId = budget.Id;
                await tiers.UpdateAsync(tier);
            }
        });

        var initial = await ResourcesAsync("NS-QUA", "KHO-BAC");
        var input = new SalesOrderInput
        {
            CustomerId = customer.Id!.Value, OrderDate = new DateOnly(2026, 12, 7),
            Lines = [new() { ProductId = product.Id!.Value, UomId = cases.Id!.Value, Quantity = 15 }]
        };
        var preview = await orders.SimulateAsync(input);
        var giftPromotion = Assert.Single(preview.Applied);
        Assert.Equal(sampleId, giftPromotion.ProgramId);
        Assert.Contains("1 Thùng Trà chanh 350 ml", giftPromotion.Explanation);
        Assert.Contains("6 Chai Trà chanh 350 ml", giftPromotion.Explanation);
        Assert.DoesNotContain("tổng tiền giảm", giftPromotion.Explanation);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));

        var saved = await orders.CreateAsync(input);
        Assert.Equal("SO-2612-00001", saved.Header.OrderNo);
        Assert.Equal("Thùng", Assert.Single(saved.Lines, line => !line.IsFreeItem).UomName);
        Assert.Equal(2, saved.Discounts.Count);
        Assert.All(saved.Discounts, benefit =>
        {
            Assert.Equal(sampleId, benefit.PromotionProgramId);
            Assert.Equal(0, benefit.DiscountAmount);
            Assert.Equal(product.Id, benefit.FreeProductId);
            var line = Assert.Single(saved.Lines, line => line.Id == benefit.SalesOrderLineId);
            Assert.True(line.IsFreeItem);
            Assert.Equal(line.Quantity, benefit.FreeQuantity);
            Assert.Equal(line.Quantity, benefit.BudgetCost);
            Assert.Equal(line.UomCode == "THUNG" ? "Thùng" : "Chai", line.UomName);
        });
        Assert.Equal((initial.Stock - 30, initial.Budget - 7, initial.Allocation + 7),
            await ResourcesAsync("NS-QUA", "KHO-BAC"));

        await orders.CancelAsync(saved.Header.Id);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));
        var second = await orders.CreateAsync(input);
        Assert.Equal("SO-2612-00002", second.Header.OrderNo);
        Assert.Equal(second.Header.Id, Assert.Single((await orders.GetListAsync(new() { Search = second.Header.OrderNo })).Items).Id);
    }

    private async Task<(decimal Stock, decimal Budget, decimal Allocation)> ResourcesAsync(
        string budgetCode = "NS-TIEN", string warehouseCode = "KHO-NAM")
    {
        (decimal, decimal, decimal) snapshot = default;
        await WithUnitOfWorkAsync(async () =>
        {
            var product = await GetRequiredService<IRepository<Product, Guid>>().GetAsync(x => x.Code == "SP001");
            var warehouse = await GetRequiredService<IRepository<Warehouse, Guid>>().GetAsync(x => x.Code == warehouseCode);
            var stock = await GetRequiredService<IRepository<ProductWarehouse, Guid>>()
                .GetAsync(x => x.ProductId == product.Id && x.WarehouseId == warehouse.Id);
            var budget = await GetRequiredService<IRepository<PromotionBudget, Guid>>().GetAsync(x => x.Code == budgetCode);
            var allocation = await GetRequiredService<IRepository<PromotionBudgetAllocation, Guid>>()
                .GetAsync(x => x.PromotionBudgetId == budget.Id && x.CompanyId == warehouse.CompanyId);
            snapshot = (stock.QuantityOnHand, budget.RemainingBudget, allocation.UsedAmount);
        });
        return snapshot;
    }
}
