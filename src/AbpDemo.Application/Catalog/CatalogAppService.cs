using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;

namespace AbpDemo.Catalog;

/// <summary>Phần dùng chung của các màn Danh mục: kiểm mã và tên, chặn mã trùng, chặn xoá thứ đang được dùng.</summary>
public abstract class CatalogAppService : AbpDemoAppService
{
    protected const int MaxCodeLength = 32;
    protected const int MaxNameLength = 255;

    protected IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    protected static (string Code, string Name) Normalize(string? code, string? name, int maxName = MaxNameLength)
    {
        code = code?.Trim().ToUpperInvariant() ?? "";
        name = name?.Trim() ?? "";
        if (code.Length is 0 or > MaxCodeLength || name.Length == 0 || name.Length > maxName)
            throw new BusinessException(CatalogErrorCodes.Fields).WithData("Max", maxName);
        return (code, name);
    }

    protected async Task EnsureCodeFreeAsync<T>(Expression<Func<T, bool>> sameCode, string code) where T : class, IEntity<Guid>
    {
        if (await Repository<T>().AnyAsync(sameCode))
            throw new BusinessException(CatalogErrorCodes.CodeExists).WithData("Code", code);
    }

    protected void EnsureUnused(string name, params (int Count, string Key)[] usages)
    {
        var used = usages.Where(x => x.Count > 0).Select(x => L[x.Key, x.Count].Value).ToList();
        if (used.Count > 0)
            throw new BusinessException(CatalogErrorCodes.InUse).WithData("Name", name).WithData("Usage", string.Join(", ", used));
    }

    /// <summary>Số chương trình khuyến mãi và mẫu điều kiện có nhắc tới giá trị này trong điều kiện.</summary>
    protected async Task<(int Programs, int Presets)> CountRuleUsageAsync(string dimension, Guid id, string code)
    {
        IReadOnlyList<DimensionValue> candidate = [new(id, code)];
        var programs = await Repository<PromotionProgram>().GetListAsync();
        var presets = await Repository<PromotionPredicatePreset>().GetListAsync();
        return (programs.Count(x => Mentions(x.RuleTreeJson)), presets.Count(x => Mentions(x.RuleTreeJson)));

        bool Mentions(string json)
        {
            try
            {
                return Visit(JsonSerializer.Deserialize<RuleTree>(json, PromotionRules.Json)?.Root);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        bool Visit(RuleNode? node) => node is not null &&
            ((node.Dimension == dimension && node.Values is { } values && PromotionRuleEvaluator.MatchesAny(values, candidate)) ||
             node.Children?.Any(Visit) == true);
    }

    protected static PromotionLookupDto Lookup(Territory x) => new(x.Id, x.Code, x.Name, x.ParentId);
}
