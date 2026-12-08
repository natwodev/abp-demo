using System;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;

namespace AbpDemo.Promotions;

public class PromotionProgram(Guid id) : FullAuditedAggregateRoot<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public PromotionType PromotionType { get; set; }
    public string ApplyFor { get; set; } = "C";
    public PromoBy PromoBy { get; set; }
    public BreakBy BreakBy { get; set; }
    public bool PromoEndDate { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public PromotionStatus Status { get; private set; }
    public int DocStatus { get; private set; }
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
    public string RuleTreeJson { get; private set; } = PromotionRules.DefaultJson;
    public string RuleTreeVersion { get; private set; } = PromotionRules.Version;
    public string RuleHash { get; private set; } = "";

    public int SubmissionNo { get; private set; }
    public Guid? SubmittedById { get; private set; }
    public string? SubmittedByName { get; private set; }
    public DateTime? SubmittedAt { get; private set; }

    public void Submit(Guid? userId, string? name, DateTime now, bool requiresApproval)
    {
        EnsureEditable();
        SubmissionNo++;
        SubmittedById = userId;
        SubmittedByName = name;
        SubmittedAt = now;
        if (requiresApproval)
            Status = PromotionStatus.PendingApproval;
        else
            Complete();
    }

    public void EnsurePending()
    {
        if (Status != PromotionStatus.PendingApproval)
            throw new BusinessException(PromotionErrorCodes.ApprovalPendingRequired);
    }

    public void FinishApproval(bool approved)
    {
        EnsurePending();
        if (approved)
        {
            Status = PromotionStatus.Completed;
            DocStatus = 1;
        }
        else
            Status = PromotionStatus.Rejected;
    }

    public void Recall()
    {
        EnsurePending();
        Status = PromotionStatus.Open;
    }

    internal void SetRules(string json, string hash)
    {
        RuleTreeJson = json;
        RuleTreeVersion = PromotionRules.Version;
        RuleHash = hash;
    }

    public void EnsureEditable()
    {
        if (!Status.IsEditable())
            throw new BusinessException(PromotionErrorCodes.PromotionOpenRequired);
    }

    public void EnsureDeletable()
    {
        if (!Status.IsDeletable())
            throw new BusinessException(PromotionErrorCodes.PromotionOpenRequired);
    }

    /// <summary>
    /// Chương trình không thể áp cho đơn ngày <paramref name="orderDate"/> dù đơn đổi thế nào: đã hủy, hoặc đã hết hạn.
    /// Danh sách «CTKM bị loại» bỏ các chương trình này cho đỡ nhiễu.
    /// </summary>
    public bool IsOutOfPlay(DateOnly orderDate) =>
        Status == PromotionStatus.Cancelled || (PromoEndDate && ToDate is { } end && orderDate > end);

    public void ReopenImportedDraft()
    {
        EnsureEditable();
        Status = PromotionStatus.Open;
    }

    public void Complete()
    {
        EnsureEditable();
        Status = PromotionStatus.Completed;
        DocStatus = 1;
    }

    public void Cancel()
    {
        if (Status != PromotionStatus.Completed)
            throw new BusinessException(PromotionErrorCodes.PromotionCompletedRequired);
        Status = PromotionStatus.Cancelled;
        DocStatus = 2;
    }
}
