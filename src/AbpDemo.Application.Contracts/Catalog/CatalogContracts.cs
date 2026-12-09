using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;

namespace AbpDemo.Catalog;

public class CatalogListInput : PagedResultRequestDto
{
    /// <summary>Tìm theo mã hoặc tên.</summary>
    public string? Search { get; set; }
}

public sealed class ProductListInput : CatalogListInput
{
    public Guid? ProductClassId { get; set; }
    public Guid? ProductHierarchyId { get; set; }
    public bool? IsActive { get; set; }
}

public sealed record ProductHierarchyDto(Guid Id, string Code, string Name, string? Name2, Guid? ParentId,
    int Level, int SortOrder, int ProductCount, DateTime CreationTime);

public sealed class SaveProductHierarchyDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Name2 { get; set; }
    public Guid? ParentId { get; set; }
    public int SortOrder { get; set; }
}

public sealed record ProductHierarchyExcelDto(string FileName, byte[] Content);

public interface IProductHierarchyAppService : IApplicationService
{
    Task<IReadOnlyList<ProductHierarchyDto>> GetTreeAsync(string? search = null);
    Task<ProductHierarchyDto> CreateAsync(SaveProductHierarchyDto input);
    Task<ProductHierarchyDto> UpdateAsync(Guid id, SaveProductHierarchyDto input);
    Task DeleteAsync(Guid id);
    Task<PagedResultDto<ProductDto>> GetProductsAsync(Guid id, CatalogListInput input);
    Task<ProductHierarchyExcelDto> ExportAsync();
}

public sealed record UnitOfMeasureDto(Guid Id, string Code, string Name);

public sealed class SaveUnitOfMeasureDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public interface IUnitOfMeasureAppService : IApplicationService
{
    Task<PagedResultDto<UnitOfMeasureDto>> GetListAsync(CatalogListInput input);
    Task<UnitOfMeasureDto> CreateAsync(SaveUnitOfMeasureDto input);
    Task<UnitOfMeasureDto> UpdateAsync(Guid id, SaveUnitOfMeasureDto input);
    Task DeleteAsync(Guid id);
}

public sealed record ProductUomDto(Guid Id, Guid UomId, string UomCode, string UomName, decimal ConversionRate,
    bool IsBase);

public sealed record ProductDto(Guid Id, string Code, string Name, Guid ProductClassId, string ProductClass,
    Guid? ProductHierarchyId, string? ProductHierarchy, Guid BaseUomId, string BaseUom, Guid? SalesUomId,
    string? SalesUom, Guid? PurchaseUomId, string? PurchaseUom, decimal SalesPrice, bool IsActive,
    IReadOnlyList<ProductUomDto>? Uoms = null);

public sealed class SaveProductUomDto
{
    public Guid UomId { get; set; }
    public decimal ConversionRate { get; set; }
}

public sealed class SaveProductDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid ProductClassId { get; set; }
    public Guid? ProductHierarchyId { get; set; }
    public Guid BaseUomId { get; set; }
    public Guid? SalesUomId { get; set; }
    public Guid? PurchaseUomId { get; set; }
    public decimal SalesPrice { get; set; }
    public bool IsActive { get; set; } = true;
    public List<SaveProductUomDto> Uoms { get; set; } = [];
}

public sealed record ProductLookupsDto(IReadOnlyList<PromotionLookupDto> ProductClasses,
    IReadOnlyList<PromotionLookupDto> Hierarchies, IReadOnlyList<PromotionLookupDto> Units);

public interface IProductAppService : IApplicationService
{
    Task<PagedResultDto<ProductDto>> GetListAsync(ProductListInput input);
    Task<ProductDto> GetAsync(Guid id);
    Task<ProductLookupsDto> GetLookupsAsync();
    Task<ProductDto> CreateAsync(SaveProductDto input);
    Task<ProductDto> UpdateAsync(Guid id, SaveProductDto input);
    Task DeleteAsync(Guid id);
}

public interface IOrderTypeAppService : IApplicationService
{
    Task<PagedResultDto<OrderTypeDto>> GetListAsync(CatalogListInput input);
    Task<OrderTypeDto> CreateAsync(SaveOrderTypeDto input);
    Task<OrderTypeDto> UpdateAsync(Guid id, SaveOrderTypeDto input);
    Task DeleteAsync(Guid id);
    /// <summary>Bộ đánh số để chọn cho loại đơn; người sửa loại đơn không cần quyền xem màn bộ đánh số.</summary>
    Task<IReadOnlyList<NumberingOptionDto>> GetNumberingsAsync();
}

public sealed record OrderTypeDto(Guid Id, string Code, string Name, bool ApplyPromotion, bool IsDefault, bool IsActive)
{
    public Guid? NumberingSequenceId { get; init; }
    /// <summary>Mã bộ đánh số đã chọn; trống nghĩa là dùng bộ mặc định.</summary>
    public string? Numbering { get; init; }
}

public sealed record NumberingOptionDto(Guid Id, string Code, string Name, bool IsActive);

public sealed class SaveOrderTypeDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool ApplyPromotion { get; set; } = true;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? NumberingSequenceId { get; set; }
}

public interface IDistributorAppService : IApplicationService
{
    Task<PagedResultDto<DistributorDto>> GetListAsync(CatalogListInput input);
    Task<IReadOnlyList<PromotionLookupDto>> GetTerritoriesAsync();
    Task<DistributorDto> CreateAsync(SaveDistributorDto input);
    Task<DistributorDto> UpdateAsync(Guid id, SaveDistributorDto input);
    Task DeleteAsync(Guid id);
}

public sealed record DistributorDto(Guid Id, string Code, string Name, Guid? TerritoryId, string? Territory);

public sealed class SaveDistributorDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? TerritoryId { get; set; }
}

public interface ICustomerAppService : IApplicationService
{
    Task<PagedResultDto<CustomerDto>> GetListAsync(CatalogListInput input);
    Task<CustomerLookupsDto> GetLookupsAsync();
    Task<CustomerDto> CreateAsync(SaveCustomerDto input);
    Task<CustomerDto> UpdateAsync(Guid id, SaveCustomerDto input);
    Task DeleteAsync(Guid id);
}

public sealed record CustomerDto(Guid Id, string Code, string Name, Guid CompanyId, string Company,
    Guid CustomerClassId, string CustomerClass, Guid SalesChannelId, string SalesChannel, Guid TerritoryId, string Territory,
    Guid? SalesPersonId, string? SalesPerson, string? Address);

public sealed class SaveCustomerDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid CompanyId { get; set; }
    public Guid CustomerClassId { get; set; }
    public Guid SalesChannelId { get; set; }
    public Guid TerritoryId { get; set; }
    public Guid? SalesPersonId { get; set; }
    public string? Address { get; set; }
}

/// <summary>ParentId của nhân viên bán là nhà phân phối họ thuộc về.</summary>
public sealed record CustomerLookupsDto(IReadOnlyList<PromotionLookupDto> Companies,
    IReadOnlyList<PromotionLookupDto> SalesPeople, IReadOnlyList<PromotionLookupDto> CustomerClasses,
    IReadOnlyList<PromotionLookupDto> SalesChannels, IReadOnlyList<PromotionLookupDto> Territories);
