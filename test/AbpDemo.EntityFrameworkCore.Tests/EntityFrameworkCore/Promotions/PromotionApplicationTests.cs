using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class PromotionApplicationTests : AbpDemoEntityFrameworkCoreTestBase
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
        Assert.Contains(preview.Rejected, x => x.Reason == PromotionReason.Expired);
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

    private async Task<(decimal Stock, decimal Budget, decimal Allocation)> ResourcesAsync()
    {
        (decimal, decimal, decimal) snapshot = default;
        await WithUnitOfWorkAsync(async () =>
        {
            var product = await GetRequiredService<IRepository<Product, Guid>>().GetAsync(x => x.Code == "SP001");
            var warehouse = await GetRequiredService<IRepository<Warehouse, Guid>>().GetAsync(x => x.Code == "KHO-NAM");
            var stock = await GetRequiredService<IRepository<ProductWarehouse, Guid>>()
                .GetAsync(x => x.ProductId == product.Id && x.WarehouseId == warehouse.Id);
            var budget = await GetRequiredService<IRepository<PromotionBudget, Guid>>().GetAsync(x => x.Code == "NS-TIEN");
            var allocation = await GetRequiredService<IRepository<PromotionBudgetAllocation, Guid>>()
                .GetAsync(x => x.PromotionBudgetId == budget.Id && x.CompanyId == warehouse.CompanyId);
            snapshot = (stock.QuantityOnHand, budget.RemainingBudget, allocation.UsedAmount);
        });
        return snapshot;
    }
}
