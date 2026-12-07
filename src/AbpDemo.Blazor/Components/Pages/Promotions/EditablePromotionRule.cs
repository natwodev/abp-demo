using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AbpDemo.Promotions;

namespace AbpDemo.Blazor.Components.Pages.Promotions;

public sealed class EditablePromotionRule
{
    public string Type { get; set; } = "ALL";
    public string? Dimension { get; set; }
    public string? Operator { get; set; }
    public string? UomCode { get; set; }
    public List<EditablePromotionRule> Children { get; } = [];
    public List<RuleValue> Values { get; } = [];

    public bool IsGroup => Type is "ALL" or "ANY" or "NOT";
    public bool HasLeaf => !IsGroup || Children.Any(x => x.HasLeaf);
    public bool CanAdd => Type != "NOT" || Children.Count == 0;
    public IEnumerable<EditablePromotionRule> Descendants() => Children.SelectMany(x => x.Descendants()).Prepend(this);

    public static EditablePromotionRule Read(string json) =>
        FromNode(JsonSerializer.Deserialize<RuleTree>(json, PromotionRules.Json)?.Root);

    private static EditablePromotionRule FromNode(RuleNode? node)
    {
        var rule = new EditablePromotionRule { Type = node?.Type ?? "ALL", Dimension = node?.Dimension,
            Operator = node?.Operator, UomCode = node?.UomCode };
        rule.Children.AddRange((node?.Children ?? []).OfType<RuleNode>().Select(FromNode));
        rule.Values.AddRange((node?.Values ?? []).OfType<RuleValue>());
        return rule;
    }

    public string ToJson() => JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, ToNode()), PromotionRules.Json);

    private RuleNode ToNode() => IsGroup
        ? new(Type, Children.Select(x => x.ToNode()).ToList())
        : new(Type, Dimension: Dimension, Operator: Operator, UomCode: UomCode, Values: Values);

    public static EditablePromotionRule Predicate(PromotionDimensionDto? dimension) => new()
    {
        Type = "PREDICATE", Dimension = dimension?.Code, Operator = dimension?.Operators.FirstOrDefault(),
        UomCode = PromotionRules.IsProductDimension(dimension?.Code) ? PromotionRules.BaseUom : null
    };
}
