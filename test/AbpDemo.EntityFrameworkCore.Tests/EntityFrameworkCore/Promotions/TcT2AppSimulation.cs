using System;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT2App
{
    [Fact]
    public async Task T2_148_RepeatedSimulationDoesNotSpendBudgetStockOrWriteOrders()
    {
        var tier = await OfferAsync(promoBy: PromoBy.Q, breakBy: BreakBy.Q, threshold: 1m, discount: 0m);
        var input = await InputAsync();
        var line = Assert.Single(input.Lines);
        var budgetId = Guid.NewGuid();
        var stockId = await WithUnitOfWorkAsync(async () =>
        {
            var warehouse = await Repository<Warehouse>().GetAsync(x => x.Code == "KHO-NAM");
            var stock = await Repository<ProductWarehouse>().GetAsync(x =>
                x.ProductId == line.ProductId && x.WarehouseId == warehouse.Id);
            stock.QuantityOnHand = 6m;
            await Repository<ProductWarehouse>().UpdateAsync(stock);
            await Repository<PromotionBudget>().InsertAsync(new(budgetId)
            {
                Code = "T2-148", Description = "Ngân sách 6 chai", ApplyFor = BudgetUnit.Quantity,
                AllocateTo = BudgetAllocationTarget.Company, Status = BudgetStatus.Completed,
                FromDate = OrderDate, ToDate = OrderDate.AddDays(1), TotalBudget = 6m, RemainingBudget = 6m
            });
            var savedTier = await Repository<PromotionBreak>().GetAsync(tier.Id);
            savedTier.PromotionBudgetId = budgetId;
            await Repository<PromotionBreak>().UpdateAsync(savedTier);
            await Repository<PromotionFreeItem>().InsertAsync(new(Guid.NewGuid())
            {
                PromotionProgramId = tier.PromotionProgramId, PromotionBreakId = tier.Id,
                ProductId = line.ProductId, UomId = line.UomId, Quantity = 6m, Idx = 1
            });
            return stock.Id;
        });
        var before = await SnapshotAsync(budgetId, stockId);
        Assert.Equal((0m, 6m, 6m, 0L, 0L), before);

        var first = await SimulateAsync(input);
        var second = await SimulateAsync(input);

        foreach (var result in new[] { first, second })
        {
            var gift = Assert.Single(result.Lines, x => x.IsFreeItem);
            Assert.Equal("SP001", gift.ProductCode);
            Assert.Equal("CHAI", gift.UomCode);
            Assert.Equal(tier.PromotionProgramId, gift.PromotionProgramId);
            Assert.Equal(6m, gift.Quantity);
        }
        Assert.Equal(before, await SnapshotAsync(budgetId, stockId));
    }

    [Fact]
    public async Task T2_175_CartonUnitIsInvalidForCaneSugar()
    {
        var input = await InputAsync();
        input.Lines = [await WithUnitOfWorkAsync(async () =>
        {
            var sugar = await LineAsync("SP020", 1m, 28_000m);
            sugar.UomId = (await Repository<UnitOfMeasure>().GetAsync(x => x.Code == "THUNG")).Id;
            return sugar;
        })];

        await AssertInvalidFirstLineAsync(input);
    }

    [Fact]
    public async Task T2_177_FourQuantityDecimalPlacesAreAccepted()
    {
        var input = await InputAsync("KH002", BoundaryDate, quantity: 0.0001m, price: 10_000m);

        var result = await SimulateAsync(input);

        var line = Assert.Single(result.Lines);
        Assert.Equal(0.0001m, line.Quantity);
        Assert.Equal(1.00m, line.Amount);
        Assert.Equal(1.00m, result.SubTotal);
    }

    [Fact]
    public async Task T2_178_FiveQuantityDecimalPlacesAreRejected()
    {
        await AssertInvalidFirstLineAsync(await InputAsync(quantity: 0.00001m, price: 10_000m));
    }

    [Fact]
    public async Task T2_179_ThreePriceDecimalPlacesAreRejected()
    {
        await AssertInvalidFirstLineAsync(await InputAsync(price: 10_000.001m));
    }

    [Fact]
    public async Task T2_180_PriceBeyondStorageLimitIsRejected()
    {
        await AssertInvalidFirstLineAsync(await InputAsync(price: 10_000_000_000_000_000.00m));
    }

    [Fact]
    public async Task T2_181_CombinedLineAmountsCanExceedTheOrderLimit()
    {
        var input = await InputAsync(price: 5_000_000_000_000_000m);
        input.Lines.Add(await WithUnitOfWorkAsync(() => LineAsync("SP001", 1m, 5_000_000_000_000_000m)));

        var error = await Assert.ThrowsAsync<BusinessException>(() => SimulateAsync(input));

        Assert.Equal(PromotionErrorCodes.OrderAmountInvalid, error.Code);
    }

    [Fact]
    public async Task T2_182_ExactMaximumMoneyAmountIsAccepted()
    {
        var input = await InputAsync(date: BoundaryDate, price: 9_999_999_999_999_999.99m);

        var result = await SimulateAsync(input);

        Assert.Equal(9_999_999_999_999_999.99m, result.SubTotal);
    }

    private async Task AssertInvalidFirstLineAsync(SalesOrderInput input)
    {
        var error = await Assert.ThrowsAsync<BusinessException>(() => SimulateAsync(input));

        Assert.Equal(PromotionErrorCodes.OrderLineInvalid, error.Code);
        Assert.Equal(1, Assert.IsType<int>(error.Data["Idx"]));
    }

    private Task<(decimal Used, decimal Remaining, decimal Stock, long Orders, long Logs)> SnapshotAsync(
        Guid budgetId, Guid stockId) => WithUnitOfWorkAsync(async () =>
    {
        var budget = await Repository<PromotionBudget>().GetAsync(budgetId);
        var stock = await Repository<ProductWarehouse>().GetAsync(stockId);
        return (budget.UsedBudget, budget.RemainingBudget, stock.QuantityOnHand,
            await Repository<SalesOrder>().GetCountAsync(), await Repository<PromotionApplicationLog>().GetCountAsync());
    });
}
