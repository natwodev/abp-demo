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
