using System;
using System.Data;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;
using Volo.Abp.Uow;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[DependsOn(typeof(AbpDemoEntityFrameworkCoreTestModule))]
public class TcT4SerializableTestModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.RemoveAll<IUnitOfWorkManager>();
        context.Services.AddSingleton<IUnitOfWorkManager, TcT4SerializableUnitOfWorkManager>();
    }
}

public class TcT4SerializableUnitOfWorkManager(UnitOfWorkManager manager) : IUnitOfWorkManager
{
    public IUnitOfWork? Current => manager.Current;

    public IUnitOfWork Begin(AbpUnitOfWorkOptions options, bool requiresNew = false)
    {
        // Preserve the test fixture's defaults while letting the explicitly serializable writes commit or roll back.
        options.IsTransactional &= options.IsolationLevel == IsolationLevel.Serializable;
        return manager.Begin(options, requiresNew);
    }

    public IUnitOfWork Reserve(string reservationName, bool requiresNew = false) =>
        manager.Reserve(reservationName, requiresNew);

    public void BeginReserved(string reservationName, AbpUnitOfWorkOptions options)
    {
        options.IsTransactional = false;
        manager.BeginReserved(reservationName, options);
    }

    public bool TryBeginReserved(string reservationName, AbpUnitOfWorkOptions options)
    {
        options.IsTransactional = false;
        return manager.TryBeginReserved(reservationName, options);
    }
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT4OrderFlowTransactions : TcT4OrderFlowBase<TcT4SerializableTestModule>
{
    [Fact]
    public async Task T4_164_Concurrent_confirmation_of_one_draft_posts_only_one_charge()
    {
        var offer = await ConfigureDiscountAsync();
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var draft = await SaveAsync(input);
        var request = Confirmation(draft, input, await Orders.PreviewAsync(input));

        var replies = await RaceAsync(orders => orders.ConfirmOrderAsync(draft.Header.Id, request),
            orders => orders.ConfirmOrderAsync(draft.Header.Id, request));

        Assert.Contains(replies, x => x.Order?.Header.Status == SalesOrderStatus.Confirmed);
        var order = await Orders.GetAsync(draft.Header.Id);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Header.Status);
        Assert.Equal(30_000m, Assert.Single(order.Discounts).BudgetCost);
        Assert.Single(order.Logs);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((order.Header.OrderNo, 30_000m), Usage(Assert.Single(budget.History)));
        Assert.Equal(70_000m, budget.Budget.Remaining);
    }

    [Fact]
    public async Task T4_166_Only_one_concurrent_order_can_spend_the_last_budget()
    {
        var offer = await ConfigureDiscountAsync(30_000m);
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var draftA = await SaveAsync(input);
        var draftB = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Equal(30_000m, quote.Simulation.DiscountTotal);
        var requestA = Confirmation(draftA, input, quote);
        var requestB = Confirmation(draftB, input, quote);

        var replies = await RaceAsync(orders => orders.ConfirmOrderAsync(draftA.Header.Id, requestA),
            orders => orders.ConfirmOrderAsync(draftB.Header.Id, requestB));

        var winner = Assert.Single(replies, x => x.Order is not null).Order!;
        Assert.Equal(SalesOrderStatus.Confirmed, winner.Header.Status);
        Assert.Equal(30_000m, winner.Header.DiscountTotal);
        var review = Assert.Single(replies, x => x.Order is null).Review;
        Assert.NotNull(review);
        Assert.Equal(400_000m, review.Simulation.NetTotal);
        var loser = winner.Header.Id == draftA.Header.Id ? draftB : draftA;
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(loser.Header.Id)).Header.Status);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((winner.Header.OrderNo, 30_000m), Usage(Assert.Single(budget.History)));
        Assert.Equal((30_000m, 0m), (budget.Budget.Used, budget.Budget.Remaining));
    }

    [Fact]
    public async Task T4_167_Only_one_concurrent_order_can_reserve_the_last_gift()
    {
        var offer = await ConfigureGiftAsync(chooseOne: false, firstStock: 6m);
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        var draftA = await SaveAsync(input);
        var draftB = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Equal(("SP002", "LOC", 1m), Gift(Assert.Single(quote.Simulation.Lines, x => x.IsFreeItem)));
        var requestA = Confirmation(draftA, input, quote);
        var requestB = Confirmation(draftB, input, quote);

        var replies = await RaceAsync(orders => orders.ConfirmOrderAsync(draftA.Header.Id, requestA),
            orders => orders.ConfirmOrderAsync(draftB.Header.Id, requestB));

        var winner = Assert.Single(replies, x => x.Order is not null).Order!;
        Assert.Equal(SalesOrderStatus.Confirmed, winner.Header.Status);
        Assert.Equal(("SP002", "LOC", 1m), Gift(Assert.Single(winner.Lines, x => x.IsFreeItem)));
        var review = Assert.Single(replies, x => x.Order is null).Review;
        Assert.NotNull(review);
        Assert.DoesNotContain(review.Simulation.Lines, x => x.IsFreeItem);
        var loser = winner.Header.Id == draftA.Header.Id ? draftB : draftA;
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(loser.Header.Id)).Header.Status);
        Assert.Equal(0m, await StockAsync(offer.WarehouseId, "SP002"));
        Assert.Equal(1m, Assert.Single((await Budgets.GetAsync(offer.BudgetId)).History).Cost);
    }

    [Fact]
    public async Task T4_168_Concurrent_cancellation_refunds_the_budget_once()
    {
        var offer = await ConfigureDiscountAsync();
        var order = await ConfirmAsync(await InputAsync("SP015", "HOP", 1, 400_000));
        var charged = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((70_000m, 70_000m), (charged.Budget.Remaining, Assert.Single(charged.Allocations).Remaining));

        await RaceAsync(orders => orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp),
            orders => orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp));

        var refunded = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((100_000m, 100_000m), (refunded.Budget.Remaining, Assert.Single(refunded.Allocations).Remaining));
        Assert.Equal(SalesOrderStatus.Cancelled, (await Orders.GetAsync(order.Header.Id)).Header.Status);
    }

    [Fact]
    public async Task T4_169_Stock_write_failure_rolls_back_the_order_and_its_budget()
    {
        var offer = await ConfigureGiftAsync(chooseOne: false);
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Equal(("SP002", "LOC", 1m), Gift(Assert.Single(quote.Simulation.Lines, x => x.IsFreeItem)));
        await WithUnitOfWorkAsync(async () =>
        {
            var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER T4_169_fail_stock BEFORE UPDATE ON "AppProductWarehouse"
                BEGIN
                    SELECT RAISE(ABORT, 'T4-169 controlled stock write failure');
                END;
                """);
        });

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() =>
            Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote)));

        Assert.Contains("T4-169 controlled stock write failure", failure.InnerException?.Message);
        var persisted = await Orders.GetAsync(draft.Header.Id);
        Assert.Equal(SalesOrderStatus.Draft, persisted.Header.Status);
        Assert.Equal(Assert.Single(draft.Lines).Id, Assert.Single(persisted.Lines).Id);
        Assert.Empty(persisted.Discounts);
        Assert.Empty(persisted.Logs);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal(10m, budget.Budget.Remaining);
        Assert.Equal(10m, Assert.Single(budget.Allocations).Remaining);
        Assert.Empty(budget.History);
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
    }

    private async Task<TResult[]> RaceAsync<TResult>(Func<ISalesOrderAppService, Task<TResult>> first,
        Func<ISalesOrderAppService, Task<TResult>> second)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attemptA = Task.Run(() => AttemptAsync(first, readyA));
        var attemptB = Task.Run(() => AttemptAsync(second, readyB));
        await Task.WhenAll(readyA.Task, readyB.Task);
        start.SetResult();
        return await Task.WhenAll(attemptA, attemptB);

        async Task<TResult> AttemptAsync(Func<ISalesOrderAppService, Task<TResult>> action, TaskCompletionSource ready)
        {
            ready.SetResult();
            await start.Task;
            using var scope = ServiceProvider.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<ISalesOrderAppService>());
        }
    }

}
