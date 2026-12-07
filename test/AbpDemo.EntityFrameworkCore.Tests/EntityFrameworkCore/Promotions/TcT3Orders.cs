using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Theory]
    [InlineData("T3-086", PromotionStatus.Open)]
    [InlineData("T3-088", PromotionStatus.PendingApproval)]
    [InlineData("T3-090", PromotionStatus.Rejected)]
    public async Task T3_Simulation_can_include_unapproved_promotions(string tc, PromotionStatus status)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var program = await MoveToAsync(await Programs.CreateAsync(Draft(tc)), status);
        var input = await DrinkOrderAsync(40, 10_000);

        var regular = await Orders.SimulateAsync(input);
        Assert.Equal((400_000m, 0m, 400_000m), (regular.SubTotal, regular.DiscountTotal, regular.NetTotal));
        Assert.Empty(regular.Applied);

        input.IncludeOpen = true;
        var preview = await Orders.SimulateAsync(input);
        Assert.Equal((400_000m, 30_000m, 370_000m), (preview.SubTotal, preview.DiscountTotal, preview.NetTotal));
        var applied = Assert.Single(preview.Applied);
        Assert.Equal(program.Id, applied.ProgramId);
        Assert.Equal(1m, Assert.Single(applied.Awards).Times);
    }

    [Theory]
    [InlineData("T3-087", PromotionStatus.Open, 0)]
    [InlineData("T3-089", PromotionStatus.PendingApproval, 0)]
    [InlineData("T3-091", PromotionStatus.Rejected, 0)]
    [InlineData("T3-092", PromotionStatus.Completed, 30_000)]
    public async Task T3_Saved_order_uses_only_completed_promotion(string tc, PromotionStatus status, int discount)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var program = await MoveToAsync(await Programs.CreateAsync(Draft(tc)), status);
        var input = await DrinkOrderAsync(40, 10_000);
        input.IncludeOpen = true;
        var saved = await Orders.CreateAsync(input);
        var reopened = await Orders.GetAsync(saved.Header.Id);
        Assert.Equal((400_000m, (decimal)discount, 400_000m - discount),
            (reopened.Header.SubTotal, reopened.Header.DiscountTotal, reopened.Header.NetTotal));
        Assert.Equal(discount == 0 ? Array.Empty<Guid>() : [program.Id],
            reopened.Discounts.Select(x => x.PromotionProgramId));
    }

    [Fact]
    public async Task T3_093_Simulation_does_not_apply_cancelled_promotions()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var program = await MoveToAsync(await Programs.CreateAsync(Draft("T3-093")), PromotionStatus.Cancelled);
        var input = await DrinkOrderAsync(40, 10_000);
        input.IncludeOpen = true;
        var preview = await Orders.SimulateAsync(input);
        Assert.DoesNotContain(preview.Applied, x => x.ProgramId == program.Id);
        Assert.Equal((0m, 400_000m), (preview.DiscountTotal, preview.NetTotal));
    }

    private Task IsolateOffersAsync(params string[] retained) => WithUnitOfWorkAsync(async () =>
    {
        foreach (var program in await Repository<PromotionProgram>().GetListAsync(x => !retained.Contains(x.Code)))
        {
            program.FromDate = TestDate.AddYears(1);
            program.ToDate = null;
            program.PromoEndDate = false;
            await Repository<PromotionProgram>().UpdateAsync(program);
        }
    });

    private async Task<SalesOrderInput> DrinkOrderAsync(decimal quantity, decimal price, string unit = "CHAI") =>
        new()
        {
            CustomerId = Assert.Single(await Lookups.GetCustomersAsync("KH001")).Id!.Value,
            OrderDate = TestDate,
            Lines = [await OrderLineAsync("SP001", unit, quantity, price)]
        };

    private async Task<SalesOrderLineInput> OrderLineAsync(string code, string unitCode, decimal quantity, decimal price)
    {
        var product = Assert.Single(await Lookups.GetProductsAsync(code), x => x.Code == code);
        var unit = Assert.Single(await Lookups.GetUnitsAsync(product.Id), x => x.Code == unitCode);
        return new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = quantity, UnitPrice = price };
    }
}
