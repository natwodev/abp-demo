using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AbpDemo.Promotions;

public enum PromotionType { D, G, L }
public enum PromoBy { A, Q, AQ, P }
public enum BreakBy { A, Q }
public enum PromotionStatus { Open, Completed, Cancelled, PendingApproval, Rejected }
public enum PromotionApprovalStatus { Waiting, Pending, Approved, Rejected, Recalled, Skipped }

public static class PromotionStatusExtensions
{
    public static bool IsEditable(this PromotionStatus status) => status is PromotionStatus.Open or PromotionStatus.Rejected;
    public static bool IsUnapproved(this PromotionStatus status) => status.IsEditable() || status == PromotionStatus.PendingApproval;
    /// <summary>Chờ duyệt và Hoàn tất không xoá được; chương trình đã hủy chỉ được ẩn (xoá mềm).</summary>
    public static bool IsDeletable(this PromotionStatus status) => status.IsEditable() || status == PromotionStatus.Cancelled;
}
public enum SelectionMode { Stack, BestDeal }
public enum ThresholdType { Percent, Quantity, Amount, Never }
public enum DimensionType { Flat, Hierarchy, Computed, ManyToMany }
public enum ProductBasedType { None, Product, ProductGroup }
public enum BudgetAllocationTarget { Company, Salesperson }
public enum BudgetUnit { Amount, Quantity, Portion }
public enum BudgetStatus { Open, Completed }
public enum PromotionAction { Created, Updated, Completed, Cancelled, Duplicated, Submitted, Approved, Rejected, Recalled }
public enum SalesOrderStatus { Confirmed, Cancelled, Draft }
public enum PromotionChangeType { Apply, NoOp }
public enum PromotionReason
{
    PromotionInactive, NotYetActive, Expired, NotFirstOrder, AlreadyUsed, Excluded,
    ExclusivityConflict, ExclusivityGroup, NotBestDeal, RuleNotMatched, MustHaveMissing,
    AmountBelowBreakpoint, QuantityBelowBreakpoint, BudgetExhausted, DiscountExceedsAmount,
    OutOfStock, ConfigurationError, GiftSelectionPending, GiftDeclined
}

public static class PromotionRules
{
    public const string Version = "1.0";
    public const string BaseUom = "BASE";
    public const string DefaultJson = """{"version":"1.0","root":{"type":"ANY","children":[{"type":"ALL","children":[]}]}}""";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    public static IReadOnlyList<string> Weekdays { get; } = Array.AsReadOnly(new[]
        { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" });

    public static bool AcceptsBudget(PromoBy promoBy, BudgetUnit unit) =>
        promoBy == PromoBy.AQ || unit == BudgetUnit.Portion ||
        (promoBy == PromoBy.Q ? unit == BudgetUnit.Quantity : unit == BudgetUnit.Amount);

    // Ô giờ của trình duyệt trả «08:30:00»; điều kiện chỉ tính đến phút nên giây phải bằng 0.
    private static readonly string[] TimeFormats = ["HH:mm", "HH:mm':00'"];

    public static bool TryParseTime(string? code, out TimeOnly value) =>
        TimeOnly.TryParseExact(code, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>Giờ viết đúng được đưa về dạng «HH:mm»; chuỗi khác giữ nguyên để bước kiểm báo lỗi.</summary>
    public static string? NormalizeTime(string? code) =>
        TryParseTime(code, out var time) ? time.ToString("HH:mm", CultureInfo.InvariantCulture) : code;

    public static bool IsProductDimension(string? dimension) =>
        dimension is "PRODUCT" or "PRODUCT_CLASS" or "PRODUCT_HIERARCHY" or "PRODUCT_GROUP";

    /// <summary>Cây không có điều kiện nào (chỉ có nhóm rỗng) nghĩa là chương trình áp cho mọi đơn.</summary>
    public static bool HasConditions(RuleNode? node) => node is not null &&
        (node.Type is "PREDICATE" or "MUST_HAVE" || node.Children?.Any(HasConditions) == true);

    private static DimensionDefinition Flat(string code, params string[] operators) =>
        new(code, DimensionType.Flat, ProductBasedType.None, operators, ["D", "G", "L"]);
    private static DimensionDefinition Computed(string code) =>
        new(code, DimensionType.Computed, ProductBasedType.None, ["IN", "NOT_IN"], ["D", "G", "L"]);

    public static IReadOnlyList<DimensionDefinition> Dimensions { get; } = Array.AsReadOnly<DimensionDefinition>(
    [
        Flat("COMPANY", "IN", "NOT_IN", "MATCH", "EXISTS"),
        Flat("CUSTOMER", "IN", "NOT_IN", "EXISTS"),
        new("CUSTOMER_GROUP", DimensionType.ManyToMany, ProductBasedType.None, ["IN", "NOT_IN"], ["L"]),
        Flat("CUSTOMER_PRICE_CLASS", "IN", "NOT_IN", "MATCH", "EXISTS"),
        Computed("DATE_RANGE"),
        Computed("DAY_OF_WEEK"),
        Flat("LOCATION", "IN", "NOT_IN"),
        new("PRODUCT", DimensionType.Flat, ProductBasedType.Product, ["IN", "NOT_IN", "MATCH", "EXISTS"], ["G", "L"]),
        new("PRODUCT_CLASS", DimensionType.Hierarchy, ProductBasedType.None, ["IN", "NOT_IN", "MATCH", "EXISTS"], ["G", "L"]),
        new("PRODUCT_HIERARCHY", DimensionType.Hierarchy, ProductBasedType.None, ["IN", "NOT_IN", "MATCH", "EXISTS"], ["G", "L"]),
        new("PRODUCT_GROUP", DimensionType.ManyToMany, ProductBasedType.ProductGroup, ["IN", "NOT_IN"], ["D", "G", "L"]),
        Flat("PROMOTION_CHANNEL", "IN", "NOT_IN"),
        new("SALES_CHANNEL", DimensionType.Hierarchy, ProductBasedType.None, ["IN", "NOT_IN", "MATCH", "EXISTS"], ["D", "G", "L"]),
        Flat("SALES_PERSON", "IN", "NOT_IN"),
        new("TERRITORY", DimensionType.Hierarchy, ProductBasedType.None, ["IN", "NOT_IN", "MATCH", "EXISTS"], []),
        Computed("TIME_OF_DAY")
    ]);
}

public sealed record DimensionDefinition(string Code, DimensionType Type, ProductBasedType ProductBased,
    IReadOnlyList<string> Operators, IReadOnlyList<string> AllowedTypes)
{
    public bool Allows(PromotionType type) => AllowedTypes.Count == 0 || AllowedTypes.Contains(type.ToString());
}

public sealed record RuleTree(string? Version, RuleNode? Root);
public sealed record RuleNode(string? Type, IReadOnlyList<RuleNode?>? Children = null, string? Dimension = null,
    string? Operator = null, string? UomCode = null, IReadOnlyList<RuleValue?>? Values = null);
public sealed record RuleValue(string? Id = null, string? Code = null, string? Name = null,
    decimal? Quantity = null, string? UomCode = null);
/// <summary><paramref name="Detail"/>: khoá lời nhắc cụ thể hơn khoá của <paramref name="Code"/>.</summary>
public sealed record RuleIssue(string Path, string Code, string? Detail = null);
