using System;
using System.Collections.Generic;
using Volo.Abp.Application.Dtos;

namespace AbpDemo.Promotions;

public class PromotionListInput : PagedResultRequestDto
{
    public string? Search { get; set; }
    public PromotionType? PromotionType { get; set; }
    public PromotionStatus? Status { get; set; }
    public bool AwaitingMyApproval { get; set; }
}

/// <summary>
/// Một dòng của danh sách CTKM. Giờ tạo / sửa là giờ máy chủ như đang lưu (không đổi múi giờ);
/// người tạo / sửa là tên đăng nhập, trống khi không rõ (dữ liệu mẫu) hoặc chưa sửa lần nào.
/// </summary>
public sealed record PromotionListItemDto(Guid Id, string Code, string Description, PromotionType PromotionType,
    PromoBy PromoBy, BreakBy BreakBy, DateOnly FromDate, DateOnly? ToDate, PromotionStatus Status,
    int DocStatus, string ConcurrencyStamp, PromotionPendingStepDto? PendingStep = null,
    DateTime CreationTime = default, string? CreatorName = null,
    DateTime? LastModificationTime = null, string? LastModifierName = null);

public class SavePromotionDto
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public PromotionType PromotionType { get; set; }
    public string? ApplyFor { get; set; }
    public PromoBy PromoBy { get; set; }
    public BreakBy BreakBy { get; set; }
    public bool PromoEndDate { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public int PromoPriorityOrder { get; set; } = 100;
    public SelectionMode SelectionMode { get; set; }
    public string? ExclusivityGroupCode { get; set; }
    public bool AutoAddFreeItem { get; set; }
    public bool ApplyOnlyThisPromo { get; set; }
    public bool FirstOrderByCustomer { get; set; }
    public bool FirstOrderByPromoProgram { get; set; }
    public bool DeductDiscountedAmountOfQuantity { get; set; }
    public bool PopupToSelectFreeItem { get; set; }
    public bool AllowInSuggestions { get; set; }
    public ThresholdType? SuggestionThresholdType { get; set; }
    public decimal? SuggestionThresholdValue { get; set; }
    public string RuleTreeJson { get; set; } = PromotionRules.DefaultJson;
    public string? ConcurrencyStamp { get; set; }
    public Guid? DuplicateSourceId { get; set; }
    public List<PromotionBreakDto> Breaks { get; set; } = [];
    public List<Guid> ExcludedPromotionIds { get; set; } = [];
}

public class PromotionDto : SavePromotionDto
{
    public Guid Id { get; set; }
    public PromotionStatus Status { get; set; }
    public int DocStatus { get; set; }
    public string RuleTreeVersion { get; set; } = PromotionRules.Version;
    public string RuleHash { get; set; } = "";
    public DateTime CreationTime { get; set; }
    public PromotionApprovalDto? Approval { get; set; }
}

public class PromotionBreakDto
{
    public Guid Id { get; set; }
    public int Idx { get; set; }
    public string Description { get; set; } = "";
    public decimal BreakValue { get; set; }
    public decimal Discount { get; set; }
    public int MaxCount { get; set; }
    public decimal UpperLimit { get; set; }
    public Guid? PromotionBudgetId { get; set; }
    public ThresholdType? SuggestedThresholdType { get; set; }
    public decimal? SuggestedThresholdValue { get; set; }
    public List<PromotionFreeItemDto> FreeItems { get; set; } = [];
}

public class PromotionFreeItemDto
{
    public Guid Id { get; set; }
    public int Idx { get; set; }
    public Guid ProductId { get; set; }
    public Guid UomId { get; set; }
    public decimal Quantity { get; set; }
    public Guid? WarehouseId { get; set; }
    public Guid? WarehouseLocationId { get; set; }
}

public sealed record PromotionVersionDto(string ConcurrencyStamp);
public sealed record ValidatePromotionRuleDto(PromotionType PromotionType, string RuleTreeJson);
public sealed record PromotionRuleIssueDto(string Path, string Code, string Message);
public sealed record PromotionRuleValidationDto(bool IsValid, IReadOnlyList<PromotionRuleIssueDto> Issues)
{
    /// <summary>Vẫn lưu được nhưng nên xem lại.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
public sealed record SavePromotionPresetDto(string Name, string? Description, PromotionType PromotionType,
    string RuleTreeJson, bool IsShared);
public sealed record PromotionPresetDto(Guid Id, string Name, string? Description, PromotionType PromotionType,
    string RuleTreeJson, bool IsShared, DateTime CreationTime);
public sealed record AddPromotionCommentDto(string Text);
public sealed record PromotionCommentDto(Guid Id, string Text, DateTime CreationTime, Guid? CreatorId, string? CreatorName);
public sealed record PromotionHistoryDto(Guid Id, PromotionAction Action, string? Note, DateTime CreationTime,
    Guid? CreatorId, string? CreatorName, int? ApprovalOrder = null, string? ApprovalLevelName = null,
    int? SubmissionNo = null);
