using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;

namespace AbpDemo.Numbering;

public interface INumberingAppService : IApplicationService
{
    Task<PagedResultDto<NumberingDto>> GetListAsync(CatalogListInput input);
    /// <summary>Số cuối của từng kỳ đã cấp (chỉ đọc). Bộ chưa lưu thì truyền id rỗng.</summary>
    Task<NumberingStateDto> GetStateAsync(Guid id);
    Task<NumberingDto> CreateAsync(SaveNumberingDto input);
    Task<NumberingDto> UpdateAsync(Guid id, SaveNumberingDto input);
    Task DeleteAsync(Guid id);
}

public sealed record NumberingDto(Guid Id, string Code, string Name, string Template, int Digits, long StartNumber,
    long Step, NumberingReset Reset, bool PerDistributor, long? WarningNumber, bool IsActive)
{
    /// <summary>Số sẽ cấp cho chứng từ ngày hôm nay; trống khi kỳ này đã hết số.</summary>
    public string? NextNumber { get; init; }
    public bool NearlyExhausted { get; init; }
    /// <summary>Mã nhà phân phối dùng làm ví dụ khi mẫu có {NPP}.</summary>
    public string? SampleDistributor { get; init; }
}

public sealed class SaveNumberingDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Template { get; set; } = "";
    public int Digits { get; set; } = 5;
    public long StartNumber { get; set; } = 1;
    public long Step { get; set; } = 1;
    public NumberingReset Reset { get; set; }
    public bool PerDistributor { get; set; }
    public long? WarningNumber { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record NumberingCounterDto(string ScopeKey, string? Distributor, string PeriodKey, long LastNumber);

/// <summary>Đủ dữ liệu để màn tự dựng dòng «Số tiếp theo» mỗi khi người dùng gõ.</summary>
public sealed record NumberingStateDto(DateOnly Today, Guid SampleDistributorId, string SampleDistributorCode,
    IReadOnlyList<NumberingCounterDto> Counters);
