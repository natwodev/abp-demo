using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT4Budget : AbpDemoEntityFrameworkCoreTestBase
{
    private static readonly DateOnly December15 = new(2026, 12, 15);
    private IPromotionBudgetAppService Budgets => GetRequiredService<IPromotionBudgetAppService>();
    private IPromotionLookupAppService Lookups => GetRequiredService<IPromotionLookupAppService>();
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();

    [Fact]
    public async Task T4_005_Zero_total_persists_all_zero_balances()
    {
        var input = NewBudget("T4-005");
        input.Total = 0;
        var budget = (await CreateAndReadAsync(input)).Budget;
        Assert.Equal((0m, 0m, 0m, 0m), (budget.Total, budget.Allocated, budget.Used, budget.Remaining));
    }

    [Fact]
    public async Task T4_008_Code_is_trimmed_and_uppercased()
    {
        var created = await Budgets.CreateAsync(NewBudget("  t4-qUa  "));
        Assert.Equal("T4-QUA", created.Budget.Code);
        Assert.Equal("T4-QUA", (await Budgets.GetAsync(created.Budget.Id)).Budget.Code);
    }

    [Fact]
    public async Task T4_009_Duplicate_normalized_code_is_rejected()
    {
        var first = await Budgets.CreateAsync(NewBudget("T4-TRUNG"));
        await ErrorAsync("Duplicate", () => Budgets.CreateAsync(NewBudget("  t4-trung  ")));
        var rows = await Budgets.GetListAsync(new() { Search = "T4-TRUNG" });
        Assert.Equal(first.Budget.Id, Assert.Single(rows.Items).Id);
    }

    [Fact]
    public async Task T4_010_Code_of_32_characters_is_preserved()
    {
        var code = new string('A', 32);
        Assert.Equal(code, (await CreateAndReadAsync(NewBudget(code))).Budget.Code);
    }

    [Fact]
    public Task T4_011_Code_of_33_characters_is_rejected() =>
        ErrorAsync("Fields", () => Budgets.CreateAsync(NewBudget(new string('A', 33))));

    [Fact]
    public Task T4_012_Whitespace_only_code_is_rejected() =>
        ErrorAsync("Fields", () => Budgets.CreateAsync(NewBudget("   ")));

    [Fact]
    public async Task T4_013_Unicode_description_of_255_characters_is_preserved()
    {
        var input = NewBudget("T4-013");
        input.Description = new string('ế', 255);
        Assert.Equal(input.Description, (await CreateAndReadAsync(input)).Budget.Description);
    }

    [Theory]
    [InlineData("T4-014", 256)]
    [InlineData("T4-015", 0)]
    public Task Invalid_description_is_rejected(string tc, int length)
    {
        var input = NewBudget(tc);
        input.Description = new string('A', length);
        return ErrorAsync("Fields", () => Budgets.CreateAsync(input));
    }

    [Fact]
    public async Task T4_016_Allocations_can_equal_total()
    {
        var input = await CompanyBudgetAsync("T4-016", 60, 40);
        var saved = await CreateAndReadAsync(input);
        Assert.Equal(100m, saved.Budget.Allocated);
        Assert.Equal(new[] { ("NPP1", 60m), ("NPP2", 40m) },
            saved.Allocations.OrderBy(row => row.Code).Select(row => (row.Code, row.Amount)));
    }

    [Fact]
    public async Task T4_017_Allocation_below_total_preserves_shared_balance()
    {
        var saved = (await CreateAndReadAsync(await CompanyBudgetAsync("T4-017", 60, 39))).Budget;
        Assert.Equal(99m, saved.Allocated);
        Assert.Equal(100m, saved.Remaining);
    }

    [Fact]
    public async Task T4_018_Overallocated_budget_is_never_created()
    {
        var input = await CompanyBudgetAsync("T4-018", 60, 41);
        await ErrorAsync("Overallocated", () => Budgets.CreateAsync(input));
        Assert.Empty((await Budgets.GetListAsync(new() { Search = input.Code })).Items);
    }

    [Fact]
    public Task T4_019_Negative_total_is_rejected()
    {
        var input = NewBudget("T4-019");
        input.Total = -1;
        return ErrorAsync("Total", () => Budgets.CreateAsync(input));
    }

    [Fact]
    public async Task T4_020_Negative_allocation_is_rejected()
    {
        var input = await CompanyBudgetAsync("T4-020", -1);
        await ErrorAsync("Amount", () => Budgets.CreateAsync(input));
    }

    [Fact]
    public async Task T4_021_Duplicate_target_is_rejected_even_below_total()
    {
        var input = await CompanyBudgetAsync("T4-021", 40);
        input.Allocations.Add(Allocation(input.Allocations[0].TargetId, 20));
        await ErrorAsync("DuplicateTarget", () => Budgets.CreateAsync(input));
    }

    [Fact]
    public async Task T4_022_Salesperson_is_not_a_company_allocation_target()
    {
        var input = NewBudget("T4-022");
        input.Allocations = [Allocation(await SalespersonAsync(), 100)];
        await ErrorAsync("Target", () => Budgets.CreateAsync(input));
    }

    [Fact]
    public async Task T4_023_Same_day_window_is_preserved()
    {
        var input = NewBudget("T4-023");
        input.FromDate = input.ToDate = December15;
        var saved = (await CreateAndReadAsync(input)).Budget;
        Assert.Equal((December15, December15), (saved.FromDate, saved.ToDate));
    }

    [Fact]
    public Task T4_024_End_date_before_start_is_rejected()
    {
        var input = NewBudget("T4-024");
        input.FromDate = December15;
        input.ToDate = December15.AddDays(-1);
        return ErrorAsync("Dates", () => Budgets.CreateAsync(input));
    }

    [Fact]
    public async Task T4_025_Unused_company_allocation_can_be_replaced_with_salesperson()
    {
        var created = await Budgets.CreateAsync(await CompanyBudgetAsync("T4-025", 100));
        var edit = Edit(created);
        edit.AllocateTo = BudgetAllocationTarget.Salesperson;
        edit.Allocations = [Allocation(await SalespersonAsync(), 100)];

        await Budgets.UpdateAsync(created.Budget.Id, edit);

        var saved = await Budgets.GetAsync(created.Budget.Id);
        Assert.Equal(BudgetAllocationTarget.Salesperson, saved.Budget.AllocateTo);
        var row = Assert.Single(saved.Allocations);
        Assert.Equal(("NV01", 100m), (row.Code, row.Amount));
    }

    [Fact]
    public async Task T4_026_Linked_budget_cannot_change_unit()
    {
        var created = await LinkedMoneyBudgetAsync();
        var opened = await ReopenAsync(created.Budget.Id);
        var edit = Edit(opened);
        edit.ApplyFor = BudgetUnit.Portion;

        await ErrorAsync("TypeLocked", () => Budgets.UpdateAsync(opened.Budget.Id, edit));

        Assert.Equal(BudgetUnit.Amount, (await Budgets.GetAsync(opened.Budget.Id)).Budget.ApplyFor);
    }

    [Fact]
    public async Task T4_027_Refunded_history_locks_allocation_target_without_tier_link()
    {
        var (budget, order) = await UsedMoneyBudgetAsync();
        await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);
        await SetGoldTierBudgetAsync(null);
        var opened = await ReopenAsync(budget.Budget.Id);
        Assert.Empty(opened.UsedBy);
        Assert.Equal(0m, opened.Budget.Used);
        var edit = Edit(opened);
        edit.AllocateTo = BudgetAllocationTarget.Salesperson;
        edit.Allocations = [Allocation(await SalespersonAsync(), 100_000)];

        await ErrorAsync("TypeLocked", () => Budgets.UpdateAsync(opened.Budget.Id, edit));

        Assert.Equal(BudgetAllocationTarget.Company, (await Budgets.GetAsync(opened.Budget.Id)).Budget.AllocateTo);
    }

    [Fact]
    public async Task T4_028_Total_can_be_reduced_to_amount_used()
    {
        var opened = await ReopenUsedBudgetAsync();
        var edit = Edit(opened);
        edit.Total = edit.Allocations[0].Amount = 30_000;

        await Budgets.UpdateAsync(opened.Budget.Id, edit);

        var saved = (await Budgets.GetAsync(opened.Budget.Id)).Budget;
        Assert.Equal((30_000m, 30_000m, 0m), (saved.Total, saved.Used, saved.Remaining));
    }

    [Fact]
    public async Task T4_029_Total_below_amount_used_is_rejected()
    {
        var opened = await ReopenUsedBudgetAsync();
        var edit = Edit(opened);
        edit.Total = edit.Allocations[0].Amount = 29_999;

        await ErrorAsync("Total", () => Budgets.UpdateAsync(opened.Budget.Id, edit));

        Assert.Equal(100_000m, (await Budgets.GetAsync(opened.Budget.Id)).Budget.Total);
    }

    [Fact]
    public async Task T4_030_Allocation_can_be_reduced_to_amount_used()
    {
        var opened = await ReopenUsedBudgetAsync();
        var edit = Edit(opened);
        edit.Allocations[0].Amount = 30_000;

        await Budgets.UpdateAsync(opened.Budget.Id, edit);

        var saved = Assert.Single((await Budgets.GetAsync(opened.Budget.Id)).Allocations);
        Assert.Equal((30_000m, 30_000m, 0m), (saved.Amount, saved.Used, saved.Remaining));
    }

    [Fact]
    public async Task T4_031_Allocation_below_amount_used_is_rejected()
    {
        var opened = await ReopenUsedBudgetAsync();
        var edit = Edit(opened);
        edit.Allocations[0].Amount = 29_999;

        await ErrorAsync("BelowUsed", () => Budgets.UpdateAsync(opened.Budget.Id, edit));

        Assert.Equal(100_000m, Assert.Single((await Budgets.GetAsync(opened.Budget.Id)).Allocations).Amount);
    }

    [Theory]
    [InlineData("T4-032", false)]
    [InlineData("T4-033", true)]
    public async Task Used_allocation_cannot_be_removed(string tc, bool refundFirst)
    {
        var (budget, order) = await UsedMoneyBudgetAsync();
        if (refundFirst)
            await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);
        var opened = await ReopenAsync(budget.Budget.Id);
        var edit = Edit(opened);
        edit.Allocations.Clear();

        await ErrorAsync("RemoveUsed", () => Budgets.UpdateAsync(opened.Budget.Id, edit));

        var saved = await Budgets.GetAsync(opened.Budget.Id);
        var allocation = Assert.Single(saved.Allocations);
        Assert.Equal("NPP1", allocation.Code);
        Assert.Equal(refundFirst ? 0m : 30_000m, allocation.Used);
        Assert.True(allocation.HasUsage, $"{tc} phải giữ dấu vết sử dụng của dòng phân bổ NPP1.");
        Assert.Equal(refundFirst ? SalesOrderStatus.Cancelled : SalesOrderStatus.Confirmed, Assert.Single(saved.History).Status);
    }

    [Fact]
    public async Task T4_038_Completed_budget_cannot_be_edited()
    {
        var (budget, _) = await UsedMoneyBudgetAsync();
        var edit = Edit(budget);
        edit.Description = "T4 sửa khi khóa";

        await ErrorAsync("Locked", () => Budgets.UpdateAsync(budget.Budget.Id, edit));

        Assert.Equal(budget.Budget.Description, (await Budgets.GetAsync(budget.Budget.Id)).Budget.Description);
    }

    [Fact]
    public async Task T4_040_Unused_open_budget_can_be_deleted()
    {
        var created = await Budgets.CreateAsync(NewBudget("T4-XOA"));
        await Budgets.DeleteAsync(created.Budget.Id, created.ConcurrencyStamp);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "T4-XOA" })).Items);
    }

    [Fact]
    public async Task T4_041_Linked_budget_cannot_be_deleted_without_order_history()
    {
        var created = await LinkedMoneyBudgetAsync();
        var opened = await ReopenAsync(created.Budget.Id);
        Assert.Single(opened.UsedBy);
        Assert.Empty(opened.History);

        await ErrorAsync("InUse", () => Budgets.DeleteAsync(opened.Budget.Id, opened.ConcurrencyStamp));

        Assert.Equal(opened.Budget.Id, (await Budgets.GetAsync(opened.Budget.Id)).Budget.Id);
    }

    [Fact]
    public async Task T4_042_Refunded_order_prevents_deletion_after_unlinking_tiers()
    {
        var (budget, order) = await UsedMoneyBudgetAsync();
        await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);
        await SetGoldTierBudgetAsync(null);
        var opened = await ReopenAsync(budget.Budget.Id);
        Assert.Equal(0m, opened.Budget.Used);
        Assert.Empty(opened.UsedBy);
        Assert.Equal(SalesOrderStatus.Cancelled, Assert.Single(opened.History).Status);

        await ErrorAsync("InUse", () => Budgets.DeleteAsync(opened.Budget.Id, opened.ConcurrencyStamp));

        Assert.Equal(opened.Budget.Id, (await Budgets.GetAsync(opened.Budget.Id)).Budget.Id);
    }

    [Fact]
    public async Task T4_043_Increasing_total_preserves_usage()
    {
        var opened = await ReopenUsedBudgetAsync();
        var edit = Edit(opened);
        edit.Total = 120_000;

        await Budgets.UpdateAsync(opened.Budget.Id, edit);

        var saved = (await Budgets.GetAsync(opened.Budget.Id)).Budget;
        Assert.Equal((120_000m, 30_000m, 90_000m), (saved.Total, saved.Used, saved.Remaining));
    }

    [Fact]
    public async Task T4_044_Editing_allocation_preserves_its_usage()
    {
        var opened = await ReopenUsedBudgetAsync();
        var edit = Edit(opened);
        edit.Allocations[0].Amount = 80_000;

        await Budgets.UpdateAsync(opened.Budget.Id, edit);

        var saved = Assert.Single((await Budgets.GetAsync(opened.Budget.Id)).Allocations);
        Assert.Equal((80_000m, 30_000m, 50_000m), (saved.Amount, saved.Used, saved.Remaining));
    }

    [Fact]
    public async Task T4_046_Committed_refund_invalidates_budget_edit_version()
    {
        var (budget, order) = await UsedMoneyBudgetAsync();
        var opened = await ReopenAsync(budget.Budget.Id);
        var staleEdit = Edit(opened);
        staleEdit.Total = 120_000;

        using (var otherScope = ServiceProvider.CreateScope())
            await otherScope.ServiceProvider.GetRequiredService<ISalesOrderAppService>()
                .CancelAsync(order.Header.Id, order.ConcurrencyStamp);

        await ErrorAsync("Concurrency", () => Budgets.UpdateAsync(opened.Budget.Id, staleEdit));
        var saved = (await Budgets.GetAsync(opened.Budget.Id)).Budget;
        Assert.Equal((100_000m, 0m, 100_000m), (saved.Total, saved.Used, saved.Remaining));
    }

    [Fact]
    public async Task T4_052_Builder_lookup_checks_date_boundary_and_budget_unit()
    {
        await CompleteLookupBudgetAsync("T4-Q", BudgetUnit.Quantity, December15);
        await CompleteLookupBudgetAsync("T4-HET", BudgetUnit.Quantity, December15.AddDays(-1));
        await CompleteLookupBudgetAsync("T4-TIEN", BudgetUnit.Amount, December15);

        var budgets = await Lookups.GetBudgetsAsync(PromoBy.Q, December15);

        Assert.Contains(budgets, row => row.Code == "T4-Q");
        Assert.DoesNotContain(budgets, row => row.Code is "T4-HET" or "T4-TIEN");
    }

    [Fact]
    public async Task T4_064_Four_decimal_places_are_stored_without_rounding()
    {
        var saved = await CreateAndReadAsync(await CompanyBudgetAsync("T4-064", 1.0001m));
        Assert.Equal(1.0001m, Assert.Single(saved.Allocations).Amount);
    }

    [Fact]
    public async Task T4_065_Five_decimal_places_are_rejected()
    {
        var input = await CompanyBudgetAsync("T4-065", 1.00001m);
        await ErrorAsync("Amount", () => Budgets.CreateAsync(input));
        Assert.Empty((await Budgets.GetListAsync(new() { Search = input.Code })).Items);
    }

    [Fact]
    public async Task T4_066_Two_concurrent_completions_consume_one_version_once()
    {
        var opened = await Budgets.CreateAsync(NewBudget("T4-HT-HAI"));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = AttemptCompletionAsync();
        var second = AttemptCompletionAsync();
        start.SetResult();

        var results = await Task.WhenAll(first, second);

        Assert.Single(results, result => result);
        var saved = await Budgets.GetAsync(opened.Budget.Id);
        Assert.Equal(BudgetStatus.Completed, saved.Budget.Status);
        Assert.NotEqual(opened.ConcurrencyStamp, saved.ConcurrencyStamp);

        async Task<bool> AttemptCompletionAsync()
        {
            using var scope = ServiceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IPromotionBudgetAppService>();
            await start.Task;
            try
            {
                var completed = await service.CompleteAsync(opened.Budget.Id, new(opened.ConcurrencyStamp));
                Assert.Equal(BudgetStatus.Completed, completed.Budget.Status);
                return true;
            }
            catch (BusinessException error) when (error.Code == "AbpDemo:BudgetConcurrency")
            {
                return false;
            }
        }
    }

    private async Task<PromotionBudgetDetailDto> CreateAndReadAsync(SavePromotionBudgetDto input)
    {
        var created = await Budgets.CreateAsync(input);
        return await Budgets.GetAsync(created.Budget.Id);
    }

    private async Task CompleteLookupBudgetAsync(string code, BudgetUnit unit, DateOnly end)
    {
        var input = NewBudget(code);
        input.ApplyFor = unit;
        input.ToDate = end;
        var budget = await Budgets.CreateAsync(input);
        await Budgets.CompleteAsync(budget.Budget.Id, new(budget.ConcurrencyStamp));
    }

    private async Task<PromotionBudgetDetailDto> LinkedMoneyBudgetAsync()
    {
        var input = await CompanyBudgetAsync("T4-TIEN", 100_000);
        input.Total = 100_000;
        input.ApplyFor = BudgetUnit.Amount;
        var opened = await Budgets.CreateAsync(input);
        var completed = await Budgets.CompleteAsync(opened.Budget.Id, new(opened.ConcurrencyStamp));
        await SetGoldTierBudgetAsync(completed.Budget.Id);
        return await Budgets.GetAsync(completed.Budget.Id);
    }

    private Task SetGoldTierBudgetAsync(Guid? budgetId) => WithUnitOfWorkAsync(async () =>
    {
        var program = await GetRequiredService<IRepository<PromotionProgram, Guid>>().GetAsync(x => x.Code == "TET27-VANG");
        var tiers = GetRequiredService<IRepository<PromotionBreak, Guid>>();
        var tier = await tiers.GetAsync(x => x.PromotionProgramId == program.Id);
        tier.PromotionBudgetId = budgetId;
        await tiers.UpdateAsync(tier);
    });

    private async Task<(PromotionBudgetDetailDto Budget, SalesOrderDetailDto Order)> UsedMoneyBudgetAsync()
    {
        var completed = await LinkedMoneyBudgetAsync();
        var customer = Assert.Single(await Lookups.GetCustomersAsync("KH001"));
        var product = Assert.Single(await Lookups.GetProductsAsync("SP015"));
        var unit = Assert.Single(await Lookups.GetUnitsAsync(product.Id), row => row.Code == "HOP");
        var previewInput = new SalesOrderPreviewInput
        {
            Order = new()
            {
                CustomerId = customer.Id!.Value,
                OrderDate = December15,
                Lines = [new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = 1, UnitPrice = 400_000 }]
            }
        };
        var preview = await Orders.PreviewAsync(previewInput);
        Assert.Equal(30_000m, preview.Simulation.DiscountTotal);
        var confirmed = await Orders.ConfirmOrderAsync(Guid.NewGuid(), new()
        {
            Preview = previewInput,
            ReviewToken = preview.ReviewToken
        });
        var order = Assert.IsType<SalesOrderDetailDto>(confirmed.Order);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Header.Status);
        var charged = await Budgets.GetAsync(completed.Budget.Id);
        Assert.Equal(30_000m, charged.Budget.Used);
        Assert.Equal(30_000m, Assert.Single(charged.Allocations).Used);
        return (charged, order);
    }

    private async Task<PromotionBudgetDetailDto> ReopenUsedBudgetAsync()
    {
        var (budget, _) = await UsedMoneyBudgetAsync();
        return await ReopenAsync(budget.Budget.Id);
    }

    private async Task<PromotionBudgetDetailDto> ReopenAsync(Guid id)
    {
        var current = await Budgets.GetAsync(id);
        return await Budgets.ReopenAsync(id, new(current.ConcurrencyStamp));
    }

    private async Task<SavePromotionBudgetDto> CompanyBudgetAsync(string code, decimal first, decimal? second = null)
    {
        var targets = (await Budgets.GetTargetsAsync()).Companies;
        var input = NewBudget(code);
        input.Allocations.Add(Allocation(Assert.Single(targets, row => row.Code == "NPP1").Id!.Value, first));
        if (second is { } amount)
            input.Allocations.Add(Allocation(Assert.Single(targets, row => row.Code == "NPP2").Id!.Value, amount));
        return input;
    }

    private async Task<Guid> SalespersonAsync() =>
        Assert.Single((await Budgets.GetTargetsAsync()).Salespeople, row => row.Code == "NV01").Id!.Value;

    private static SavePromotionBudgetAllocationDto Allocation(Guid target, decimal amount) =>
        new() { TargetId = target, Amount = amount };

    private static SavePromotionBudgetDto NewBudget(string code) => new()
    {
        Code = code,
        Description = "Quỹ thử T4",
        AllocateTo = BudgetAllocationTarget.Company,
        ApplyFor = BudgetUnit.Portion,
        FromDate = new(2026, 12, 1),
        ToDate = new(2026, 12, 31),
        Total = 100
    };

    private static SavePromotionBudgetDto Edit(PromotionBudgetDetailDto budget) => new()
    {
        Code = budget.Budget.Code,
        Description = budget.Budget.Description,
        AllocateTo = budget.Budget.AllocateTo,
        ApplyFor = budget.Budget.ApplyFor,
        FromDate = budget.Budget.FromDate,
        ToDate = budget.Budget.ToDate,
        Total = budget.Budget.Total,
        ConcurrencyStamp = budget.ConcurrencyStamp,
        Allocations = budget.Allocations.Select(row => Allocation(row.TargetId, row.Amount)).ToList()
    };

    private static async Task ErrorAsync(string key, Func<Task> action) =>
        Assert.Equal("AbpDemo:Budget" + key, (await Assert.ThrowsAsync<BusinessException>(action)).Code);
}
