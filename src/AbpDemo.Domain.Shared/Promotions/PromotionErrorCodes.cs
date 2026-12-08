namespace AbpDemo.Promotions;

public static class PromotionErrorCodes
{
    public const string Prefix = "AbpDemo:";
    public const string PromotionOpenRequired = Prefix + "PromotionOpenRequired";
    public const string PromotionCompletedRequired = Prefix + "PromotionCompletedRequired";
    public const string PromotionFields = Prefix + "PromotionFields";
    public const string PromotionDates = Prefix + "PromotionDates";
    public const string PromotionCodeExists = Prefix + "PromotionCodeExists";
    public const string PromotionCodeDeleted = Prefix + "PromotionCodeDeleted";
    public const string PromotionBreakRequired = Prefix + "PromotionBreakRequired";
    public const string PromotionBreakInvalid = Prefix + "PromotionBreakInvalid";
    public const string PromotionBreakBudget = Prefix + "PromotionBreakBudget";
    public const string PromotionBreakGiftRequired = Prefix + "PromotionBreakGiftRequired";
    public const string PromotionGiftInvalid = Prefix + "PromotionGiftInvalid";
    public const string PromotionExclusionInvalid = Prefix + "PromotionExclusionInvalid";
    public const string PromotionThreshold = Prefix + "PromotionThreshold";
    public const string PromotionConcurrency = Prefix + "PromotionConcurrency";
    public const string PromotionPresetInvalid = Prefix + "PromotionPresetInvalid";
    public const string PromotionCommentInvalid = Prefix + "PromotionCommentInvalid";
    public const string PromotionLookupDimension = Prefix + "PromotionLookupDimension";
    public const string ApprovalPendingRequired = Prefix + "ApprovalPendingRequired";
    public const string ApprovalStepChanged = Prefix + "ApprovalStepChanged";
    public const string ApprovalComment = Prefix + "ApprovalComment";
    public const string ApprovalSetup = Prefix + "ApprovalSetup";
    public const string ApprovalNotAllowed = Prefix + "ApprovalNotAllowed";
    public const string ApprovalRecallNotAllowed = Prefix + "ApprovalRecallNotAllowed";
    public const string ImageType = Prefix + "ImageType";
    public const string ImageSize = Prefix + "ImageSize";
    public const string ImageLimit = Prefix + "ImageLimit";
    public const string OrderFields = Prefix + "OrderFields";
    public const string OrderChannel = Prefix + "OrderChannel";
    public const string OrderLocation = Prefix + "OrderLocation";
    public const string OrderLineInvalid = Prefix + "OrderLineInvalid";
    public const string OrderAmountInvalid = Prefix + "OrderAmountInvalid";
    public const string OrderChanged = Prefix + "OrderChanged";
    public const string OrderGiftSelectionInvalid = Prefix + "OrderGiftSelectionInvalid";
    public const string OrderLedgerInvalid = Prefix + "OrderLedgerInvalid";
    public const string OrderTypeInvalid = Prefix + "OrderTypeInvalid";
    public const string OrderTypeInactive = Prefix + "OrderTypeInactive";
    public const string OrderCompanyMismatch = Prefix + "OrderCompanyMismatch";
}
