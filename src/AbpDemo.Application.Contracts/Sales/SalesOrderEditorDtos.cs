using System;
using System.Collections.Generic;
using System.Linq;
using AbpDemo.Promotions;

namespace AbpDemo.Sales;

public sealed record SalesOrderEditorLookupsDto(IReadOnlyList<PromotionLookupDto> Customers,
    IReadOnlyList<PromotionLookupDto> Products, IReadOnlyList<PromotionLookupDto> Channels,
    IReadOnlyDictionary<Guid, IReadOnlyList<PromotionLookupDto>> Units)
{
    public IReadOnlyList<SalesOrderTypeDto> OrderTypes { get; init; } = [];
    public IReadOnlyList<PromotionLookupDto> Companies { get; init; } = [];
}

public sealed record SalesOrderTypeDto(Guid Id, string Code, string Name, bool ApplyPromotion, bool IsDefault, bool IsActive);

public sealed record SalesOrderCustomerDto(string Name, string Company, string? SalesPerson, string CustomerClass,
    string SalesChannel, string Territory, string? Address, IReadOnlyList<PromotionLookupDto> Locations,
    IReadOnlyDictionary<Guid, decimal> Stock);

public sealed record SalesOrderGiftSelectionDto(Guid BreakId, int? LineIdx, IReadOnlyList<Guid> ItemIds);
public sealed record SalesOrderGiftOptionDto(Guid Id, string Product, string Unit, decimal Quantity, decimal Available,
    bool CanSelect);
public sealed record SalesOrderGiftGroupDto(Guid BreakId, int? LineIdx, string Program, string Tier, bool ChooseOne,
    bool Pending, IReadOnlyList<SalesOrderGiftOptionDto> Options, IReadOnlyList<Guid> Selected);
public sealed record SalesOrderSuggestionGiftDto(string Product, string Unit, decimal Quantity);
public sealed record SalesOrderSuggestionDto(Guid ProgramId, string Program, Guid ProductId, Guid UomId, int? LineIdx,
    string Product, string Unit, decimal Quantity, decimal? Percent, decimal Discount,
    IReadOnlyList<SalesOrderSuggestionGiftDto> Gifts, bool ChooseOne);

public sealed class SalesOrderPreviewInput
{
    public SalesOrderInput Order { get; set; } = new();
    public List<SalesOrderGiftSelectionDto> GiftSelections { get; set; } = [];
}

public sealed class SalesOrderWriteInput
{
    public SalesOrderPreviewInput Preview { get; set; } = new();
    public string? ConcurrencyStamp { get; set; }
    public string? ReviewToken { get; set; }
}

public sealed record SalesOrderPreviewDto(PromotionSimulationDto Simulation, string ReviewToken,
    IReadOnlyList<SalesOrderGiftGroupDto> GiftGroups, IReadOnlyList<SalesOrderSuggestionDto> Suggestions)
{
    public bool NeedsGiftSelection => GiftGroups.Any(x => x.Pending);
    /// <summary>Không tính được khuyến mãi; xác nhận thì đơn không có khuyến mãi nào.</summary>
    public bool CalculationFailed { get; init; }
}

public sealed record SalesOrderConfirmationDto(SalesOrderDetailDto? Order, SalesOrderPreviewDto? Review);
