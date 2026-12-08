using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Localization;
using Microsoft.Extensions.Localization;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Services;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

public sealed record ValidatedPromotionDraft(string RuleTreeJson, string RuleHash,
    IReadOnlyList<(Guid ProductId, Guid? UomId, decimal? Quantity)> ProductLinks);

public class PromotionManager(PromotionRuleValidator validator, PromotionCatalog catalog) : DomainService
{
    private IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    public async Task SaveAsync(PromotionProgram program, string rules, IReadOnlyList<PromotionBreak> breaks,
        IReadOnlyList<PromotionFreeItem> gifts, IReadOnlySet<Guid> exclusions, bool isNew)
    {
        var validation = await ValidateDraftAsync(program, rules, breaks, gifts, exclusions);
        if (isNew)
            await Repository<PromotionProgram>().InsertAsync(program);
        await SaveDetailsAsync(program, breaks, gifts, exclusions, validation, replace: !isNew);
    }

    public async Task<ValidatedPromotionDraft> ValidateDraftAsync(PromotionProgram program, string rules,
        IReadOnlyList<PromotionBreak> breaks, IReadOnlyList<PromotionFreeItem> gifts,
        IReadOnlySet<Guid> exclusions, IReadOnlySet<Guid>? newProgramIds = null)
    {
        program.EnsureEditable();
        program.Code = program.Code.Trim().ToUpperInvariant();
        program.Description = program.Description.Trim();
        program.ExclusivityGroupCode = program.ExclusivityGroupCode?.Trim().ToUpperInvariant();
        if (FieldProblem(program) is { } field)
            throw Invalid(PromotionErrorCodes.PromotionFields, field.Column, field.Detail);
        if (program.PromoEndDate)
        {
            program.ToDate ??= program.FromDate == DateOnly.MaxValue ? program.FromDate : program.FromDate.AddDays(1);
            if (program.ToDate < program.FromDate)
                throw new BusinessException(PromotionErrorCodes.PromotionDates);
        }
        else
            program.ToDate = null;

        ValidateThreshold(program.SuggestionThresholdType, program.SuggestionThresholdValue);
        var id = program.Id;
        await EnsureCodeFreeAsync(program.Code, id);

        var tree = ValidateRules(program.PromotionType, rules);
        var normalized = JsonSerializer.Serialize(tree, PromotionRules.Json);
        program.SetRules(normalized, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))));
        var products = await catalog.GetProductsAsync();
        var giftLookup = gifts.ToLookup(x => x.PromotionBreakId);
        if (breaks.Count == 0)
            throw new BusinessException(PromotionErrorCodes.PromotionBreakRequired);
        var budgets = (await Repository<PromotionBudget>().GetListAsync()).ToDictionary(x => x.Id);
        var warehouses = (await Repository<ProductWarehouse>().GetListAsync()).Select(x => (x.ProductId, x.WarehouseId)).ToHashSet();
        var locations = (await Repository<WarehouseLocation>().GetListAsync()).ToDictionary(x => x.Id);
        foreach (var tier in breaks)
        {
            if (TierProblem(program.PromoBy, tier) is { } problem)
                throw Invalid(PromotionErrorCodes.PromotionBreakInvalid, problem.Column, problem.Detail).WithData("Idx", tier.Idx);
            ValidateThreshold(tier.SuggestedThresholdType, tier.SuggestedThresholdValue);

            if (tier.PromotionBudgetId is { } budgetId &&
                (!budgets.TryGetValue(budgetId, out var budget) || budget.Status != BudgetStatus.Completed ||
                    program.FromDate < budget.FromDate || program.FromDate > budget.ToDate ||
                    !PromotionRules.AcceptsBudget(program.PromoBy, budget.ApplyFor)))
                throw new BusinessException(PromotionErrorCodes.PromotionBreakBudget).WithData("Idx", tier.Idx);
            if (program.PromoBy is PromoBy.Q or PromoBy.AQ && !giftLookup[tier.Id].Any())
                throw new BusinessException(PromotionErrorCodes.PromotionBreakGiftRequired).WithData("Idx", tier.Idx);
        }

        foreach (var gift in gifts)
        {
            if (gift.Quantity <= 0 || !Fits(gift.Quantity, 4) ||
                !products.TryGetValue(gift.ProductId, out var product) || !product.Units.Any(x => x.Id == gift.UomId) ||
                (gift.WarehouseId is { } warehouse && !warehouses.Contains((gift.ProductId, warehouse))) ||
                (gift.WarehouseLocationId is { } location &&
                    (!locations.TryGetValue(location, out var item) || item.WarehouseId != gift.WarehouseId)))
                throw new BusinessException(PromotionErrorCodes.PromotionGiftInvalid).WithData("Idx", gift.Idx)
                    .WithData("Tier", breaks.First(x => x.Id == gift.PromotionBreakId).Idx);
        }

        var excludedIds = exclusions.Where(x => newProgramIds?.Contains(x) != true).ToArray();
        if (exclusions.Contains(id) || await Repository<PromotionProgram>().CountAsync(x => excludedIds.Contains(x.Id)) != excludedIds.Length)
            throw new BusinessException(PromotionErrorCodes.PromotionExclusionInvalid);

        var links = ProductLinks(tree.Root!, products.Values).Distinct().ToList();
        return new(normalized, program.RuleHash, links);
    }

    public async Task SaveDetailsAsync(PromotionProgram program, IReadOnlyList<PromotionBreak> breaks,
        IReadOnlyList<PromotionFreeItem> gifts, IReadOnlySet<Guid> exclusions, ValidatedPromotionDraft validation, bool replace)
    {
        var id = program.Id;
        var budgetLock = LazyServiceProvider.LazyGetRequiredService<IPromotionBudgetWriteLock>();
        foreach (var budget in breaks.Where(x => x.PromotionBudgetId.HasValue).DistinctBy(x => x.PromotionBudgetId)
            .OrderBy(x => x.PromotionBudgetId))
            if (!await budgetLock.TryLockEligibleAsync(budget.PromotionBudgetId!.Value, program.PromoBy, program.FromDate))
                throw new BusinessException(PromotionErrorCodes.PromotionBreakBudget).WithData("Idx", budget.Idx);
        program.SetRules(validation.RuleTreeJson, validation.RuleHash);
        if (replace)
        {
            // ABP advances the concurrency stamp when EF updates the aggregate itself.
            // A change to only the breaks, gifts or exclusions must also update the aggregate.
            var now = Clock.Now;
            program.LastModificationTime = program.LastModificationTime is { } previous && previous >= now
                ? previous.AddTicks(1)
                : now;
            await Repository<PromotionProgram>().UpdateAsync(program);
            await ClearDetailsAsync(id);
        }
        await InsertAsync(breaks);
        await InsertAsync(gifts);
        await InsertAsync(exclusions.Select(x => new PromotionExclusion(GuidGenerator.Create())
            { PromotionProgramId = id, ExcludedPromotionProgramId = x }));
        var links = validation.ProductLinks;
        if (program.PromotionType == PromotionType.G)
            await InsertAsync(links.Select(x => new PromotionProductBundle(GuidGenerator.Create())
                { PromotionProgramId = id, ProductId = x.ProductId, UomId = x.UomId, Quantity = x.Quantity }));
        else
            await InsertAsync(links.Select(x => new PromotionProduct(GuidGenerator.Create())
                { PromotionProgramId = id, ProductId = x.ProductId, UomId = x.UomId, MinQuantity = x.Quantity }));
    }

    public async Task DeleteAsync(PromotionProgram program)
    {
        program.EnsureDeletable();
        // Chương trình đã hủy có thể đã được áp cho đơn cũ: chỉ ẩn (xoá mềm), giữ nguyên mức, quà, sản phẩm để chi tiết
        // đơn, lịch sử ngân sách và tệp Excel cũ vẫn đọc được. Bản nháp chưa từng được áp nên xoá luôn phần chi tiết.
        if (program.Status.IsEditable())
            await ClearDetailsAsync(program.Id);
        // Chương trình khác đang loại trừ chương trình này thì bỏ dòng loại trừ, để màn sửa của chúng vẫn lưu được.
        await Repository<PromotionExclusion>().DeleteAsync(x => x.ExcludedPromotionProgramId == program.Id);
        await Repository<PromotionProgram>().DeleteAsync(program);
    }

    /// <summary>Mã đã có chương trình dùng, kể cả chương trình đã xoá, thì báo lỗi nói rõ trường hợp nào.</summary>
    public async Task EnsureCodeFreeAsync(string code, Guid id)
    {
        PromotionProgram? taken;
        using (LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<ISoftDelete>())
            taken = await Repository<PromotionProgram>().FindAsync(x => x.Code == code && x.Id != id);
        if (taken is not null)
            throw new BusinessException(taken.IsDeleted ? PromotionErrorCodes.PromotionCodeDeleted
                : PromotionErrorCodes.PromotionCodeExists).WithData("Code", code);
    }

    public RuleTree ValidateRules(PromotionType type, string json)
    {
        var (tree, issues) = validator.Validate(type, json);
        if (issues.FirstOrDefault() is { } issue)
        {
            var error = new BusinessException(PromotionErrorCodes.Prefix + issue.Code).WithData("Path", issue.Path);
            throw issue.Detail is { } detail ? error.WithData("Detail", Text(detail)) : error;
        }
        return tree!;
    }

    private string Text(string key) =>
        LazyServiceProvider.LazyGetRequiredService<IStringLocalizer<AbpDemoResource>>()[PromotionErrorCodes.Prefix + key];

    // Mã lỗi giữ nguyên theo nhóm; "Detail" nói chính xác sai gì, "Field" để tệp Excel chỉ đúng cột.
    private BusinessException Invalid(string code, string column, string detail) =>
        new BusinessException(code).WithData("Field", column).WithData("Detail", Text(detail));

    private static (string Column, string Detail)? FieldProblem(PromotionProgram program) =>
        program.Code.Length == 0 ? ("Code", "CodeRequired") :
        program.Code.Length > 32 ? ("Code", "CodeTooLong") :
        program.Description.Length is 0 or > 255 ? ("Description", "NameLength") :
        program.FromDate == default ? ("From", "FromDateRequired") :
        program.ApplyFor.Length is 0 or > 8 ? ("ApplyFor", "ApplyForLength") :
        program.ExclusivityGroupCode?.Length > 64 ? ("Group", "GroupTooLong") :
        !Enum.IsDefined(program.PromotionType) ? ("Type", "OptionInvalid") :
        !Enum.IsDefined(program.PromoBy) ? ("PromoBy", "OptionInvalid") :
        !Enum.IsDefined(program.BreakBy) ? ("BreakBy", "OptionInvalid") :
        !Enum.IsDefined(program.SelectionMode) ? ("Selection", "OptionInvalid") : null;

    private static (string Column, string Detail)? TierProblem(PromoBy promoBy, PromotionBreak tier) =>
        string.IsNullOrWhiteSpace(tier.Description) || tier.Description.Length > 500 ? ("Description", "TierDescription") :
        tier.BreakValue <= 0 ? ("BreakValue", "TierValuePositive") :
        !Fits(tier.BreakValue, 4) ? ("BreakValue", "TierValueScale") :
        tier.MaxCount < 0 ? ("MaxCount", "TierMaxCount") :
        tier.UpperLimit < 0 || !Fits(tier.UpperLimit, 2) ? ("Cap", "TierUpperLimit") :
        !Fits(tier.Discount, 2) ? ("Discount", "TierDiscountScale") :
        promoBy != PromoBy.Q && tier.Discount <= 0 ? ("Discount", "TierDiscountPositive") :
        promoBy == PromoBy.P && tier.Discount > 100 ? ("Discount", "TierPercentTooHigh") : null;

    private async Task ClearDetailsAsync(Guid id)
    {
        await Repository<PromotionFreeItem>().DeleteAsync(x => x.PromotionProgramId == id);
        await Repository<PromotionBreak>().DeleteAsync(x => x.PromotionProgramId == id);
        await Repository<PromotionExclusion>().DeleteAsync(x => x.PromotionProgramId == id);
        await Repository<PromotionProduct>().DeleteAsync(x => x.PromotionProgramId == id);
        await Repository<PromotionProductBundle>().DeleteAsync(x => x.PromotionProgramId == id);
        await LazyServiceProvider.LazyGetRequiredService<IUnitOfWorkManager>().Current!.SaveChangesAsync();
    }

    private async Task InsertAsync<T>(IEnumerable<T> rows) where T : class, IEntity<Guid>
    {
        var items = rows.ToList();
        if (items.Count > 0)
            await Repository<T>().InsertManyAsync(items);
    }

    private static IEnumerable<(Guid ProductId, Guid? UomId, decimal? Quantity)> ProductLinks(
        RuleNode node, IEnumerable<EngineProduct> products, bool negated = false)
    {
        if (node.Type == "MUST_HAVE" || (node.Type == "PREDICATE" && PromotionRules.IsProductDimension(node.Dimension)))
        {
            if (negated == (node.Operator != "NOT_IN"))
                yield break;
            var dimension = node.Type == "MUST_HAVE" ? "PRODUCT" : node.Dimension!;
            foreach (var product in products)
            {
                var candidates = dimension == "PRODUCT" ? [new DimensionValue(product.Id, product.Code)]
                    : product.Attributes.GetValueOrDefault(dimension) ?? [];
                foreach (var value in node.Values!.Where(v => PromotionRuleEvaluator.MatchesAny([v], candidates)))
                {
                    var uom = product.FindUnit(value!.UomCode ?? node.UomCode ?? PromotionRules.BaseUom);
                    yield return (product.Id, uom?.Id, value.Quantity);
                }
            }
        }

        foreach (var child in node.Children ?? [])
            foreach (var link in ProductLinks(child!, products, negated ^ (node.Type == "NOT")))
                yield return link;
    }

    public static bool Fits(decimal value, int scale) =>
        decimal.Round(value, scale) == value &&
        Math.Abs(value) < (scale == 2 ? 10_000_000_000_000_000m : 100_000_000_000_000m);

    private static void ValidateThreshold(ThresholdType? type, decimal? value)
    {
        if ((type is null or ThresholdType.Never && value.HasValue) ||
            (type.HasValue && !Enum.IsDefined(type.Value)) ||
            (value is { } amount && (amount < 0 || !Fits(amount, 4))))
            throw new BusinessException(PromotionErrorCodes.PromotionThreshold);
    }

}
