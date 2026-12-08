using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Permissions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

[ExposeServices(typeof(PromotionBudgetAppService), typeof(IPromotionBudgetAppService), typeof(IPromotionBudgetExcelAppService))]
[Authorize(AbpDemoPermissions.Promotions.Budgets)]
public partial class PromotionBudgetAppService(IPromotionBudgetWriteLock writeLock)
    : AbpDemoAppService, IPromotionBudgetAppService, IPromotionBudgetExcelAppService
{
    private IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    public virtual async Task<PagedResultDto<PromotionBudgetItemDto>> GetListAsync(PromotionBudgetListInput input)
    {
        var query = await FilterAsync(input);
        var count = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        return new(count, rows.Select(Item).ToList());
    }

    public virtual async Task<PromotionBudgetDetailDto> GetAsync(Guid id) =>
        await DetailAsync(await Repository<PromotionBudget>().GetAsync(id));

    public virtual async Task<PromotionBudgetTargetsDto> GetTargetsAsync() => new(
        (await Repository<Company>().GetListAsync()).OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList(),
        (await Repository<SalesPerson>().GetListAsync()).OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList());

    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionBudgetDetailDto> CreateAsync(SavePromotionBudgetDto input)
    {
        var budget = new PromotionBudget(GuidGenerator.Create());
        await ValidateAsync(input, budget, [], [], linked: false, used: false, await GetTargetsAsync());
        await InsertBudgetAsync(budget, input);
        await CurrentUnitOfWork!.SaveChangesAsync();
        return await DetailAsync(budget);
    }

    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionBudgetDetailDto> UpdateAsync(Guid id, SavePromotionBudgetDto input)
    {
        var budget = await LockAsync(id, input.ConcurrencyStamp);
        EnsureStatus(budget, BudgetStatus.Open);
        var allocations = await AllocationsAsync(id);
        var orders = await UsageRowsAsync(id);
        var usedAllocationIds = await HistoricalAllocationsAsync(id, orders);
        var linked = await Repository<PromotionBreak>().AnyAsync(x => x.PromotionBudgetId == id);
        await ValidateAsync(input, budget, allocations, usedAllocationIds, linked, orders.Count > 0, await GetTargetsAsync());

        var byTarget = allocations.ToDictionary(x => Target(x, budget.AllocateTo));
        var retainTargets = input.AllocateTo == budget.AllocateTo
            ? input.Allocations.Select(x => x.TargetId).ToHashSet() : [];
        foreach (var (target, row) in byTarget)
            if (!retainTargets.Contains(target))
                await Repository<PromotionBudgetAllocation>().DeleteAsync(row);

        foreach (var row in input.Allocations)
        {
            if (retainTargets.Contains(row.TargetId) && byTarget.TryGetValue(row.TargetId, out var existing))
                existing.AllocatedAmount = row.Amount;
            else
                await InsertAllocationAsync(budget.Id, input.AllocateTo, row);
        }
        Apply(budget, input);
        // LockAsync already advanced the version, including for allocation-only edits.
        await CurrentUnitOfWork!.SaveChangesAsync();
        return await DetailAsync(budget);
    }

    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [UnitOfWork(true)]
    public virtual Task<PromotionBudgetDetailDto> CompleteAsync(Guid id, PromotionVersionDto version) =>
        ChangeStatusAsync(id, version.ConcurrencyStamp, BudgetStatus.Open, BudgetStatus.Completed);

    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [UnitOfWork(true)]
    public virtual Task<PromotionBudgetDetailDto> ReopenAsync(Guid id, PromotionVersionDto version) =>
        ChangeStatusAsync(id, version.ConcurrencyStamp, BudgetStatus.Completed, BudgetStatus.Open);

    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id, string concurrencyStamp)
    {
        var budget = await LockAsync(id, concurrencyStamp);
        if (budget.UsedBudget != 0 || await Repository<PromotionBreak>().AnyAsync(x => x.PromotionBudgetId == id) ||
            await Repository<SalesOrderDiscount>().AnyAsync(x => x.PromotionBudgetId == id))
            throw Error("InUse");
        await Repository<PromotionBudget>().DeleteAsync(budget);
    }

    private async Task<PromotionBudgetDetailDto> ChangeStatusAsync(Guid id, string stamp, BudgetStatus from, BudgetStatus to)
    {
        var budget = await LockAsync(id, stamp);
        EnsureStatus(budget, from);
        budget.Status = to;
        await CurrentUnitOfWork!.SaveChangesAsync();
        return await DetailAsync(budget);
    }

    private async Task<PromotionBudget> LockAsync(Guid id, string? stamp)
    {
        if (stamp is null || !await writeLock.TryLockAsync(id, stamp))
            throw Error("Concurrency");
        return await Repository<PromotionBudget>().GetAsync(id);
    }

    private static void EnsureStatus(PromotionBudget budget, BudgetStatus status)
    {
        if (budget.Status != status)
            throw Error("Locked");
    }

    private async Task ValidateAsync(SavePromotionBudgetDto input, PromotionBudget budget,
        IReadOnlyList<PromotionBudgetAllocation> allocations, HashSet<Guid> usedAllocationIds,
        bool linked, bool used, PromotionBudgetTargetsDto targets)
    {
        input.Code = input.Code?.Trim().ToUpperInvariant() ?? "";
        input.Description = input.Description?.Trim() ?? "";
        if (input.Code.Length is 0 or > 32 || input.Description.Length is 0 or > 255 ||
            !Enum.IsDefined(input.AllocateTo) || !Enum.IsDefined(input.ApplyFor) || input.Allocations is null ||
            input.Allocations.Any(x => x is null))
            throw Error("Fields");
        if (input.FromDate == default || input.ToDate < input.FromDate)
            throw Error("Dates", "From");
        if (input.Total < 0 || !PromotionManager.Fits(input.Total, 4) || input.Total < budget.UsedBudget)
            throw Error("Total", "BudgetTotal");
        if (await Repository<PromotionBudget>().AnyAsync(x => x.Code.ToUpper() == input.Code && x.Id != budget.Id))
            throw Error("Duplicate", "BudgetCode");
        if ((linked || used || budget.UsedBudget > 0) &&
            (input.ApplyFor != budget.ApplyFor || input.AllocateTo != budget.AllocateTo))
            throw Error("TypeLocked");

        var validTargets = Targets(targets, input.AllocateTo).Select(x => x.Id).ToHashSet();
        var amounts = new Dictionary<Guid, decimal>();
        var total = 0m;
        foreach (var row in input.Allocations)
        {
            if (!validTargets.Contains(row.TargetId))
                throw Error("Target");
            if (!amounts.TryAdd(row.TargetId, row.Amount))
                throw Error("DuplicateTarget");
            if (row.Amount < 0 || !PromotionManager.Fits(row.Amount, 4))
                throw Error("Amount");
            total += row.Amount;
            if (total > input.Total)
                throw Error("Overallocated", "BudgetTotal");
        }

        foreach (var old in allocations)
        {
            var hasUsage = old.UsedAmount > 0 || usedAllocationIds.Contains(old.Id);
            if (input.AllocateTo != budget.AllocateTo || !amounts.TryGetValue(Target(old, budget.AllocateTo), out var amount))
            {
                if (hasUsage)
                    throw Error("RemoveUsed");
            }
            else if (amount < old.UsedAmount)
                throw Error("BelowUsed");
        }
    }

    private async Task InsertBudgetAsync(PromotionBudget budget, SavePromotionBudgetDto input)
    {
        Apply(budget, input);
        await Repository<PromotionBudget>().InsertAsync(budget);
        foreach (var row in input.Allocations)
            await InsertAllocationAsync(budget.Id, input.AllocateTo, row);
    }

    private static void Apply(PromotionBudget budget, SavePromotionBudgetDto input)
    {
        budget.Code = input.Code;
        budget.Description = input.Description;
        budget.AllocateTo = input.AllocateTo;
        budget.ApplyFor = input.ApplyFor;
        budget.FromDate = input.FromDate;
        budget.ToDate = input.ToDate;
        budget.TotalBudget = input.Total;
        budget.AllocatedBudget = input.Allocations.Sum(x => x.Amount);
        budget.RemainingBudget = budget.TotalBudget - budget.UsedBudget;
    }

    private Task<PromotionBudgetAllocation> InsertAllocationAsync(Guid budgetId, BudgetAllocationTarget target,
        SavePromotionBudgetAllocationDto input) => Repository<PromotionBudgetAllocation>().InsertAsync(new(GuidGenerator.Create())
    {
        PromotionBudgetId = budgetId,
        CompanyId = target == BudgetAllocationTarget.Company ? input.TargetId : null,
        SalesPersonId = target == BudgetAllocationTarget.Salesperson ? input.TargetId : null,
        AllocatedAmount = input.Amount
    });

    private async Task<PromotionBudgetDetailDto> DetailAsync(PromotionBudget budget, PromotionBudgetTargetsDto? lookups = null)
    {
        var id = budget.Id;
        var targets = Targets(lookups ?? await GetTargetsAsync(), budget.AllocateTo).ToDictionary(x => x.Id.GetValueOrDefault());
        var allocations = await AllocationsAsync(id);
        var tiers = await Repository<PromotionBreak>().GetListAsync(x => x.PromotionBudgetId == id);
        var usage = await UsageRowsAsync(id);
        var orderIds = usage.Select(x => x.SalesOrderId).Distinct().ToArray();
        var programIds = usage.Select(x => x.PromotionProgramId).Concat(tiers.Select(x => x.PromotionProgramId)).Distinct().ToArray();
        Dictionary<Guid, PromotionProgram> programs;
        using (LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<ISoftDelete>())
            programs = (await Repository<PromotionProgram>().GetListAsync(x => programIds.Contains(x.Id))).ToDictionary(x => x.Id);
        var orders = (await Repository<SalesOrder>().GetListAsync(x => orderIds.Contains(x.Id))).ToDictionary(x => x.Id);
        var customerIds = orders.Values.Select(x => x.CustomerId).Distinct().ToArray();
        var customers = (await Repository<Customer>().GetListAsync(x => customerIds.Contains(x.Id))).ToDictionary(x => x.Id);
        var usedIds = await HistoricalAllocationsAsync(id, usage);
        return new(Item(budget), budget.ConcurrencyStamp, usage.Count > 0 || budget.UsedBudget > 0,
            allocations.Select(x =>
            {
                var targetId = Target(x, budget.AllocateTo);
                var target = targets.GetValueOrDefault(targetId);
                return new PromotionBudgetAllocationDto(targetId, target?.Code ?? "", target?.Name ?? "", x.AllocatedAmount,
                    x.UsedAmount, x.UsedAmount > 0 || usedIds.Contains(x.Id));
            }).OrderBy(x => x.Code).ToList(),
            tiers.Where(x => programs.ContainsKey(x.PromotionProgramId)).Select(x =>
            {
                var program = programs[x.PromotionProgramId];
                return new PromotionBudgetLinkDto(program.Id, program.Code, program.Description, x.Idx, x.Description)
                {
                    ProgramDeleted = program.IsDeleted
                };
            }).OrderBy(x => x.Code).ThenBy(x => x.Tier).ToList(),
            usage.GroupBy(x => (x.SalesOrderId, x.PromotionProgramId)).Select(g =>
            {
                var order = orders[g.Key.SalesOrderId];
                var program = programs.GetValueOrDefault(g.Key.PromotionProgramId);
                return new PromotionBudgetUsageDto(order.OrderNo, order.OrderDate, customers[order.CustomerId].Name,
                    program?.Code ?? "", program?.Description ?? "", g.Sum(x => x.BudgetCost), order.Status);
            }).OrderByDescending(x => x.Date).ThenBy(x => x.OrderNo).ThenBy(x => x.ProgramCode).ToList());
    }

    private Task<List<PromotionBudgetAllocation>> AllocationsAsync(Guid id) =>
        Repository<PromotionBudgetAllocation>().GetListAsync(x => x.PromotionBudgetId == id);

    private Task<List<SalesOrderDiscount>> UsageRowsAsync(Guid id) =>
        Repository<SalesOrderDiscount>().GetListAsync(x => x.PromotionBudgetId == id);

    private async Task<HashSet<Guid>> HistoricalAllocationsAsync(Guid budgetId, IReadOnlyList<SalesOrderDiscount> usage)
    {
        var orders = usage.Select(x => x.SalesOrderId).Distinct().ToArray();
        if (orders.Length == 0)
            return [];
        var logs = await Repository<PromotionApplicationLog>().GetListAsync(x =>
            x.SalesOrderId.HasValue && orders.Contains(x.SalesOrderId.Value) && x.ChangeType == PromotionChangeType.Apply);
        var ids = new HashSet<Guid>();
        foreach (var log in logs)
        {
            var ledger = JsonSerializer.Deserialize<SalesOrderAppService.OrderLog>(log.RawJson, PromotionRules.Json)
                ?? throw new BusinessException(PromotionErrorCodes.OrderLedgerInvalid);
            foreach (var charge in ledger.Movements.Charges)
                if (charge.BudgetId == budgetId && charge.AllocationId is { } id)
                    ids.Add(id);
        }
        return ids;
    }

    private async Task<IQueryable<PromotionBudget>> FilterAsync(PromotionBudgetListInput input)
    {
        var query = await Repository<PromotionBudget>().GetQueryableAsync();
        if (input.Status is { } status)
            query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.Contains(search) || x.Description.ToUpper().Contains(search));
        }
        return query;
    }

    private static PromotionBudgetItemDto Item(PromotionBudget x) => new(x.Id, x.Code, x.Description, x.AllocateTo,
        x.ApplyFor, x.FromDate, x.ToDate, x.Status, x.TotalBudget, x.AllocatedBudget, x.UsedBudget, x.TotalBudget - x.UsedBudget);
    private static Guid Target(PromotionBudgetAllocation x, BudgetAllocationTarget by) =>
        (by == BudgetAllocationTarget.Company ? x.CompanyId : x.SalesPersonId).GetValueOrDefault();
    private static IReadOnlyList<PromotionLookupDto> Targets(PromotionBudgetTargetsDto targets, BudgetAllocationTarget by) =>
        by == BudgetAllocationTarget.Company ? targets.Companies : targets.Salespeople;
    private static BusinessException Error(string key, string? field = null)
    {
        var error = new BusinessException(PromotionErrorCodes.Prefix + "Budget" + key);
        return field is null ? error : error.WithData("Field", field);
    }
}
