using System;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT2App
{
    [Fact]
    public async Task T2_086_ConfirmedOrderWithoutDiscountStillCountsAsPriorOrder()
    {
        var tier = await OfferAsync(firstCustomerOrder: true);
        await AddHistoryAsync("KH001", SalesOrderStatus.Confirmed);

        var result = await SimulateAsync(await InputAsync());

        AssertRejected(result, tier, PromotionReason.NotFirstOrder);
    }

    [Fact]
    public async Task T2_087_CancelledOrderDoesNotCountAsPriorOrder()
    {
        var tier = await OfferAsync(firstCustomerOrder: true);
        await AddHistoryAsync("KH001", SalesOrderStatus.Cancelled);

        AssertApplied(await SimulateAsync(await InputAsync()), tier);
    }

    [Fact]
    public async Task T2_088_ConfirmedBenefitFromAnotherProgramDoesNotCountAsPriorUse()
    {
        var tier = await OfferAsync(firstProgramUse: true);
        var yesterday = OrderDate.AddDays(-1);
        var previousTier = await OfferAsync("T2-PREVIOUS", from: yesterday, to: yesterday);
        await AddHistoryAsync("KH001", SalesOrderStatus.Confirmed, previousTier);

        AssertApplied(await SimulateAsync(await InputAsync()), tier);
    }

    [Fact]
    public async Task T2_089_ConfirmedBenefitFromTheSameProgramCountsAsPriorUse()
    {
        var tier = await OfferAsync(firstProgramUse: true, from: OrderDate.AddDays(-1));
        await AddHistoryAsync("KH001", SalesOrderStatus.Confirmed, tier);

        var result = await SimulateAsync(await InputAsync());

        AssertRejected(result, tier, PromotionReason.AlreadyUsed);
        Assert.Equal(0m, result.DiscountTotal);
    }

    [Fact]
    public async Task T2_090_CancelledBenefitDoesNotCountAsPriorUse()
    {
        var tier = await OfferAsync(firstProgramUse: true, from: OrderDate.AddDays(-1));
        await AddHistoryAsync("KH001", SalesOrderStatus.Cancelled, tier);

        AssertApplied(await SimulateAsync(await InputAsync()), tier);
    }

    [Fact]
    public async Task T2_091_AnotherCustomersHistoryDoesNotAffectEitherFirstOrderGate()
    {
        var tier = await OfferAsync(firstCustomerOrder: true, firstProgramUse: true, from: OrderDate.AddDays(-1));
        await AddHistoryAsync("KH001", SalesOrderStatus.Confirmed, tier);

        AssertApplied(await SimulateAsync(await InputAsync("KH002")), tier);
    }

    [Fact]
    public async Task T2_092_CustomerFirstOrderGateTakesPrecedenceOverProgramUse()
    {
        var tier = await OfferAsync(firstCustomerOrder: true, firstProgramUse: true, from: OrderDate.AddDays(-1));
        await AddHistoryAsync("KH001", SalesOrderStatus.Confirmed, tier);

        var result = await SimulateAsync(await InputAsync());

        AssertRejected(result, tier, PromotionReason.NotFirstOrder);
        Assert.Single(result.Rejected);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task T2_101_CustomerTerritoryMatchesItsParent()
    {
        var tier = await OfferAsync(ruleJson: Rule("TERRITORY", "NAM"));

        AssertApplied(await SimulateAsync(await InputAsync()), tier);
    }

    [Fact]
    public async Task T2_102_CustomerSalesChannelMatchesItsParent()
    {
        var tier = await OfferAsync(ruleJson: Rule("SALES_CHANNEL", "GT"));

        AssertApplied(await SimulateAsync(await InputAsync("KH002")), tier);
    }

    [Fact]
    public async Task T2_103_ParentProductClassDiscountsOnlyTheDescendantProductLine()
    {
        var tier = await OfferAsync(ruleJson: Rule("PRODUCT_CLASS", "DU", "BASE"), type: PromotionType.L,
            promoBy: PromoBy.P, threshold: 100_000m, discount: 10m);
        var input = await InputAsync();
        input.Lines.Add(await WithUnitOfWorkAsync(() => LineAsync("SP015", 1m, 100_000m)));

        var result = await SimulateAsync(input);

        AssertApplied(result, tier);
        Assert.Collection(result.Lines,
            softDrink =>
            {
                Assert.Equal("SP001", softDrink.ProductCode);
                Assert.Equal(10_000m, softDrink.Discount);
            },
            food =>
            {
                Assert.Equal("SP015", food.ProductCode);
                Assert.Equal(0m, food.Discount);
            });
    }

    [Fact]
    public async Task T2_104_PromotionChannelComesFromTheOrder()
    {
        var tier = await OfferAsync(ruleJson: Rule("PROMOTION_CHANNEL", "WEB"));
        var input = await InputAsync();
        input.PromotionChannelId = await WithUnitOfWorkAsync(async () =>
            (await Repository<PromotionChannel>().GetAsync(x => x.Code == "WEB")).Id);

        AssertApplied(await SimulateAsync(input), tier);
    }

    [Fact]
    public async Task T2_105_CustomerSalespersonWinsOverTheLoggedInUsername()
    {
        var tier = await OfferAsync(ruleJson: Rule("SALES_PERSON", "NV02"));
        var input = await InputAsync();

        var result = await SimulateAsync(input, username: "NV02");

        AssertRejected(result, tier, PromotionReason.RuleNotMatched);
    }

    [Fact]
    public async Task T2_106_WarehouseLocationComesFromTheOrder()
    {
        var tier = await OfferAsync(ruleJson: Rule("LOCATION", "KHO-NAM-B"));
        var input = await InputAsync();
        input.WarehouseLocationId = await WithUnitOfWorkAsync(async () =>
            (await Repository<WarehouseLocation>().GetAsync(x => x.Code == "KHO-NAM-B")).Id);

        AssertApplied(await SimulateAsync(input), tier);
    }

    private Task AddHistoryAsync(string customerCode, SalesOrderStatus status, PromotionBreak? benefit = null) =>
        WithUnitOfWorkAsync(async () =>
        {
            var customer = await CustomerAsync(customerCode);
            var line = await LineAsync("SP001", 1m, 100_000m);
            var discount = benefit is null ? 0m : 10_000m;
            var order = await Repository<SalesOrder>().InsertAsync(new(Guid.NewGuid())
            {
                CustomerId = customer.Id, CompanyId = customer.CompanyId, SalesPersonId = customer.SalesPersonId,
                OrderNo = "T2-HISTORY", OrderDate = OrderDate.AddDays(-1), Status = status,
                SubTotal = 100_000m, DiscountTotal = discount, NetTotal = 100_000m - discount
            });
            await Repository<SalesOrderLine>().InsertAsync(new(Guid.NewGuid())
            {
                SalesOrderId = order.Id, Idx = 1, ProductId = line.ProductId, UomId = line.UomId,
                Quantity = 1m, UnitPrice = 100_000m, Amount = 100_000m
            });
            if (benefit is not null)
            {
                await Repository<SalesOrderDiscount>().InsertAsync(new(Guid.NewGuid())
                {
                    SalesOrderId = order.Id, PromotionProgramId = benefit.PromotionProgramId,
                    PromotionBreakId = benefit.Id, DiscountAmount = discount
                });
            }
        });
}
