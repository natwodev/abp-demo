using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp.Authorization;
using Volo.Abp.Domain.Repositories;
using Xunit;
using OrderPermissions = AbpDemo.Permissions.AbpDemoPermissions.SalesOrders;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public class TcT4SalesPermissions : TcT4AuthorizationTestBase
{
    private const string Seller = "T4Seller";
    private const string Actor = "T4Actor";
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();

    [Fact]
    public async Task T4_219_Create_can_save_draft()
    {
        await GrantAsync(Actor, OrderPermissions.Default, OrderPermissions.Create);
        using var principal = AsRole(Actor);
        var input = await InputAsync();
        var id = Guid.NewGuid();
        await Orders.SaveDraftAsync(id, new() { Preview = input });
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(id)).Header.Status);
    }

    [Fact]
    public async Task T4_220_View_only_cannot_update_draft()
    {
        var fixture = await CreateSourceAsync();
        await GrantAsync(Actor, OrderPermissions.Default);
        using var principal = AsRole(Actor);
        fixture.Write.Preview.Order.Lines[0].Quantity = 2;
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Orders.SaveDraftAsync(fixture.OrderId, fixture.Write));
        Assert.Equal(1m, Assert.Single((await Orders.GetAsync(fixture.OrderId)).Lines).Quantity);
    }

    [Fact]
    public async Task T4_221_View_only_cannot_duplicate()
    {
        var fixture = await CreateSourceAsync();
        await GrantAsync(Actor, OrderPermissions.Default);
        using var principal = AsRole(Actor);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Orders.DuplicateAsync(fixture.OrderId, Guid.NewGuid()));
        Assert.Equal(fixture.OrderId, Assert.Single((await Orders.GetListAsync(new())).Items).Id);
    }

    [Fact]
    public async Task T4_222_Create_cannot_confirm_or_charge_budget()
    {
        var budget = await PrepareBudgetAsync();
        var fixture = await CreateSourceAsync(quote: true);
        await GrantAsync(Actor, OrderPermissions.Default, OrderPermissions.Create);
        using var principal = AsRole(Actor);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Orders.ConfirmOrderAsync(fixture.OrderId, fixture.Write));
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(fixture.OrderId)).Header.Status);
        Assert.Equal((0m, 100_000m), await BudgetBalanceAsync(budget));
    }

    [Fact]
    public async Task T4_223_Confirm_can_confirm_another_sellers_draft()
    {
        var fixture = await CreateSourceAsync();
        await GrantAsync(Actor, OrderPermissions.Default, OrderPermissions.Confirm);
        using var principal = AsRole(Actor);
        var existing = await Orders.GetAsync(fixture.OrderId);
        fixture.Write.Preview.Order.Lines = existing.Lines.Select(line => new SalesOrderLineInput
        {
            ProductId = line.ProductId, UomId = line.UomId, Quantity = line.Quantity, UnitPrice = line.UnitPrice
        }).ToList();
        var current = await Orders.PreviewAsync(fixture.Write.Preview);
        Assert.False(current.NeedsGiftSelection);
        fixture.Write.ReviewToken = current.ReviewToken;
        var result = await Orders.ConfirmOrderAsync(fixture.OrderId, fixture.Write);
        Assert.Null(result.Review);
        Assert.Equal(SalesOrderStatus.Confirmed, (await Orders.GetAsync(fixture.OrderId)).Header.Status);
    }

    [Fact]
    public async Task T4_224_No_cancel_permission_cannot_refund()
    {
        var budget = await PrepareBudgetAsync();
        var fixture = await CreateSourceAsync(quote: true, confirmed: true);
        Assert.Equal((30_000m, 70_000m), await BudgetBalanceAsync(budget));
        await GrantAsync(Actor, OrderPermissions.Default, OrderPermissions.Create, OrderPermissions.Confirm);
        using var principal = AsRole(Actor);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Orders.CancelAsync(fixture.OrderId, fixture.Write.ConcurrencyStamp));
        Assert.Equal(SalesOrderStatus.Confirmed, (await Orders.GetAsync(fixture.OrderId)).Header.Status);
        Assert.Equal((30_000m, 70_000m), await BudgetBalanceAsync(budget));
    }

    [Fact]
    public async Task T4_225_Cancel_can_cancel_another_sellers_confirmed_order()
    {
        var fixture = await CreateSourceAsync(confirmed: true);
        await GrantAsync(Actor, OrderPermissions.Default, OrderPermissions.Cancel);
        using var principal = AsRole(Actor);
        await Orders.CancelAsync(fixture.OrderId, fixture.Write.ConcurrencyStamp);
        Assert.Equal(SalesOrderStatus.Cancelled, (await Orders.GetAsync(fixture.OrderId)).Header.Status);
    }

    private async Task<(Guid OrderId, SalesOrderWriteInput Write)> CreateSourceAsync(bool quote = false, bool confirmed = false)
    {
        await GrantAsync(Seller, OrderPermissions.Default, OrderPermissions.Create, OrderPermissions.Confirm);
        using var principal = AsRole(Seller);
        var id = Guid.NewGuid();
        var input = await InputAsync();
        var draft = await Orders.SaveDraftAsync(id, new() { Preview = input });
        var write = new SalesOrderWriteInput { Preview = input, ConcurrencyStamp = draft.ConcurrencyStamp };
        if (quote || confirmed)
        {
            var preview = await Orders.PreviewAsync(input);
            if (quote)
                Assert.Equal(30_000m, preview.Simulation.DiscountTotal);
            write.ReviewToken = preview.ReviewToken;
        }
        if (confirmed)
        {
            var result = await Orders.ConfirmOrderAsync(id, write);
            write.ConcurrencyStamp = Assert.IsType<SalesOrderDetailDto>(result.Order).ConcurrencyStamp;
        }
        return (id, write);
    }

    private async Task<SalesOrderPreviewInput> InputAsync()
    {
        var lookups = await Orders.GetEditorLookupsAsync();
        var customer = Assert.Single(lookups.Customers, x => x.Code == "KH001");
        var product = Assert.Single(lookups.Products, x => x.Code == "SP015");
        var unit = Assert.Single(lookups.Units[product.Id!.Value], x => x.Code == "HOP");
        return new()
        {
            Order = new()
            {
                CustomerId = customer.Id!.Value, OrderDate = new(2026, 12, 15),
                Lines = [new() { ProductId = product.Id.Value, UomId = unit.Id!.Value, Quantity = 1, UnitPrice = 400_000m }]
            }
        };
    }

    private Task<Guid> PrepareBudgetAsync() => WithUnitOfWorkAsync(async () =>
    {
        var budgets = GetRequiredService<IRepository<PromotionBudget, Guid>>();
        var funds = await budgets.GetAsync(x => x.Code == "NS-TIEN");
        var companies = GetRequiredService<IRepository<Company, Guid>>();
        var target = await companies.GetAsync(x => x.Code == "NPP1");
        var allocations = GetRequiredService<IRepository<PromotionBudgetAllocation, Guid>>();
        foreach (var allocation in await allocations.GetListAsync(x => x.PromotionBudgetId == funds.Id))
        {
            allocation.AllocatedAmount = allocation.CompanyId == target.Id ? 100_000m : 0m;
            await allocations.UpdateAsync(allocation);
        }
        funds.TotalBudget = funds.RemainingBudget = funds.AllocatedBudget = 100_000m;
        await budgets.UpdateAsync(funds);
        return funds.Id;
    });

    private Task<(decimal Used, decimal Remaining)> BudgetBalanceAsync(Guid id) => WithUnitOfWorkAsync(async () =>
    {
        var budget = await GetRequiredService<IRepository<PromotionBudget, Guid>>().GetAsync(id);
        return (budget.UsedBudget, budget.RemainingBudget);
    });
}

