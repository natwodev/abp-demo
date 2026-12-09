using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Catalog;

[Authorize(AbpDemoPermissions.ProductHierarchies.Default)]
public class ProductHierarchyAppService : CatalogAppService, IProductHierarchyAppService
{
    public virtual async Task<IReadOnlyList<ProductHierarchyDto>> GetTreeAsync(string? search = null)
    {
        var nodes = await Repository<ProductHierarchy>().GetListAsync();
        var products = await Repository<Product>().GetListAsync();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var all = nodes.ToDictionary(x => x.Id);
            var visible = new HashSet<Guid>();
            foreach (var match in nodes.Where(x => Contains(x.Code, search) || Contains(x.Name, search)))
            {
                var current = match;
                while (visible.Add(current.Id) && current.ParentId is { } parent && all.TryGetValue(parent, out var next))
                    current = next;
            }
            nodes = nodes.Where(x => visible.Contains(x.Id)).ToList();
        }
        return Map(nodes, products).ToList();
    }

    public virtual async Task<PagedResultDto<ProductDto>> GetProductsAsync(Guid id, CatalogListInput input)
    {
        var nodes = await Repository<ProductHierarchy>().GetListAsync();
        if (!nodes.Any(x => x.Id == id))
            throw new EntityNotFoundException(typeof(ProductHierarchy), id);
        var ids = ProductHierarchyTools.Descendants(nodes, id);
        var query = await Repository<Product>().GetQueryableAsync();
        query = query.Where(x => x.ProductHierarchyId.HasValue && ids.Contains(x.ProductHierarchyId.Value));
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        var total = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        return new(total, await ProductAppService.MapAsync(rows, Repository<UnitOfMeasure>(), Repository<ProductClass>(),
            Repository<ProductHierarchy>(), Repository<ProductUom>()));
    }

    [Authorize(AbpDemoPermissions.ProductHierarchies.Create)]
    [UnitOfWork(true)]
    public virtual async Task<ProductHierarchyDto> CreateAsync(SaveProductHierarchyDto input)
    {
        var item = new ProductHierarchy(GuidGenerator.Create());
        await ApplyAsync(item, input, isNew: true);
        await Repository<ProductHierarchy>().InsertAsync(item, autoSave: true);
        return (await GetTreeAsync()).Single(x => x.Id == item.Id);
    }

    [Authorize(AbpDemoPermissions.ProductHierarchies.Update)]
    [UnitOfWork(true)]
    public virtual async Task<ProductHierarchyDto> UpdateAsync(Guid id, SaveProductHierarchyDto input)
    {
        var item = await Repository<ProductHierarchy>().GetAsync(id);
        await ApplyAsync(item, input, isNew: false);
        await Repository<ProductHierarchy>().UpdateAsync(item, autoSave: true);
        return (await GetTreeAsync()).Single(x => x.Id == item.Id);
    }

    [Authorize(AbpDemoPermissions.ProductHierarchies.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<ProductHierarchy>().GetAsync(id);
        var (programs, presets) = await CountRuleUsageAsync("PRODUCT_HIERARCHY", id, item.Code);
        EnsureUnused(item.Name,
            (await Repository<ProductHierarchy>().CountAsync(x => x.ParentId == id), "CatalogUI:UsageChildren"),
            (await Repository<Product>().CountAsync(x => x.ProductHierarchyId == id), "CatalogUI:UsageProducts"),
            (programs, "CatalogUI:UsagePrograms"), (presets, "CatalogUI:UsagePresets"));
        await Repository<ProductHierarchy>().DeleteAsync(item, autoSave: true);
    }

    public virtual async Task<ProductHierarchyExcelDto> ExportAsync()
    {
        var nodes = await Repository<ProductHierarchy>().GetListAsync();
        var products = await Repository<Product>().GetListAsync();
        var rows = Map(nodes, products).ToList();
        var byId = rows.ToDictionary(x => x.Id);
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Cây sản phẩm");
        var headers = new[] { "Mã nút", "Tên", "Mô tả 2", "Cấp", "Mã nút cha", "Số SP" };
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;
        foreach (var (row, index) in rows.Select((x, i) => (x, i + 2)))
        {
            sheet.Cell(index, 1).Value = row.Code;
            sheet.Cell(index, 2).Value = row.Name;
            sheet.Cell(index, 3).Value = row.Name2;
            sheet.Cell(index, 4).Value = row.Level;
            sheet.Cell(index, 5).Value = row.ParentId is { } parent && byId.TryGetValue(parent, out var parentRow) ? parentRow.Code : "";
            sheet.Cell(index, 6).Value = row.ProductCount;
        }
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return new("cay-san-pham.xlsx", stream.ToArray());
    }

    private async Task ApplyAsync(ProductHierarchy item, SaveProductHierarchyDto input, bool isNew)
    {
        var (code, name) = Normalize(input.Code, input.Name, ProductHierarchy.MaxNameLength);
        if (!isNew && !string.Equals(code, item.Code, StringComparison.OrdinalIgnoreCase))
            code = item.Code;
        await EnsureCodeFreeAsync<ProductHierarchy>(x => x.Id != item.Id && x.Code.ToUpper() == code, code);
        ProductHierarchy? parent = null;
        if (isNew && input.ParentId is { } parentId)
        {
            parent = await Repository<ProductHierarchy>().FindAsync(parentId)
                ?? throw new EntityNotFoundException(typeof(ProductHierarchy), parentId);
            if (parent.Level >= 6)
                throw new BusinessException(CatalogErrorCodes.HierarchyDepth);
        }
        else if (!isNew && input.ParentId != item.ParentId)
            throw new BusinessException(CatalogErrorCodes.HierarchyParent);
        item.Code = code;
        item.Name = name;
        item.Name2 = string.IsNullOrWhiteSpace(input.Name2) ? null : input.Name2.Trim()[..Math.Min(input.Name2.Trim().Length, ProductHierarchy.MaxNameLength)];
        item.ParentId = isNew ? input.ParentId : item.ParentId;
        item.Level = parent is null ? (isNew ? 1 : item.Level) : parent.Level + 1;
        item.SortOrder = input.SortOrder;
    }

    private static IEnumerable<ProductHierarchyDto> Map(IReadOnlyList<ProductHierarchy> nodes, IReadOnlyList<Product> products)
    {
        var productCounts = products.Where(x => x.ProductHierarchyId.HasValue).GroupBy(x => x.ProductHierarchyId!.Value)
            .ToDictionary(x => x.Key, x => x.Count());
        return nodes.OrderBy(x => x.Level).ThenBy(x => x.SortOrder).ThenBy(x => x.Code).Select(node =>
        {
            var descendants = ProductHierarchyTools.Descendants(nodes, node.Id);
            return new ProductHierarchyDto(node.Id, node.Code, node.Name, node.Name2, node.ParentId, node.Level, node.SortOrder,
                descendants.Sum(x => productCounts.GetValueOrDefault(x)), node.CreationTime);
        });
    }

    private static bool Contains(string value, string term) => RemoveMarks(value).Contains(RemoveMarks(term), StringComparison.OrdinalIgnoreCase);
    private static string RemoveMarks(string value) => string.Concat(value.Normalize(System.Text.NormalizationForm.FormD)
        .Where(x => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(x) != System.Globalization.UnicodeCategory.NonSpacingMark)).Replace('đ', 'd').Replace('Đ', 'D');
}
