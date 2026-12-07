using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Volo.Abp.Domain.Services;

namespace AbpDemo.Promotions;

public class PromotionRuleValidator : DomainService
{
    public (RuleTree? Tree, IReadOnlyList<RuleIssue> Issues) Validate(PromotionType type, string? json)
    {
        RuleTree? tree;
        try
        {
            tree = json is null || json.Length > 200_000 ? null : JsonSerializer.Deserialize<RuleTree>(json, PromotionRules.Json);
        }
        catch (JsonException)
        {
            tree = null;
        }

        if (tree?.Root is null || tree.Version != PromotionRules.Version)
            return (null, [new("$", "RuleDocument")]);

        var issues = new List<RuleIssue>();
        var nodes = 0;
        Inspect(tree.Root, "$.root", 1);
        return (tree, issues);

        void Inspect(RuleNode? node, string path, int depth)
        {
            void Issue(string code, string? detail = null) => issues.Add(new(path, code, detail));
            if (depth > 10 || ++nodes > 1000)
            {
                Issue(depth > 10 ? "RuleDepth" : "RuleSize");
                return;
            }

            if (node?.Type is "ALL" or "ANY" or "NOT")
            {
                var count = node.Children?.Count ?? 0;
                // The builder's canonical empty tree means the program has no conditions.
                var emptyDefault = path == "$.root.children[0]" && tree.Root.Type == "ANY" &&
                    tree.Root.Children?.Count == 1 && node.Type == "ALL";
                if (node.Type == "NOT" ? count != 1 : count == 0 && !emptyDefault)
                    Issue("RuleGroupChildren");
                if (node.Children is not null)
                    for (var i = 0; i < count && nodes <= 1000; i++)
                        Inspect(node.Children[i], $"{path}.children[{i}]", depth + 1);
                return;
            }

            if (node?.Type is not ("PREDICATE" or "MUST_HAVE"))
            {
                Issue("RuleNodeType");
                return;
            }

            if (node.Children?.Count > 0)
                Issue("RuleLeafChildren");

            var values = node.Values;
            if (values is null || values.Count == 0 || values.Any(v => v is null ||
                (string.IsNullOrWhiteSpace(v.Id) && string.IsNullOrWhiteSpace(v.Code))))
            {
                Issue("RuleValues");
                return;
            }

            if (node.Type == "MUST_HAVE")
            {
                if (values.Any(v => v!.Quantity is null or <= 0 || string.IsNullOrWhiteSpace(v.UomCode)))
                    Issue("RuleMustHave");
                return;
            }

            var dimension = PromotionRules.Dimensions.FirstOrDefault(d => d.Code == node.Dimension);
            if (dimension is null || !dimension.Allows(type))
                Issue("RuleDimension");
            else if (node.Operator is null || !dimension.Operators.Contains(node.Operator))
                Issue("RuleOperator");

            if (node.Operator == "MATCH" && values.Count != 1)
                Issue("RuleMatchValue");
            if (PromotionRules.IsProductDimension(node.Dimension) && string.IsNullOrWhiteSpace(node.UomCode))
                Issue("RuleUom");
            if (node.Dimension == "DATE_RANGE" && !TryDates(values, out _, out _))
                Issue("RuleDateRange", values.All(v => IsDate(v!.Code, out _)) ? "RuleDateOrder" : "RuleDateFormat");
            if (node.Dimension == "TIME_OF_DAY" && !TryTimes(values, out _, out _))
                Issue("RuleTimeRange", values.All(v => IsTime(v!.Code, out _)) ? "RuleTimeOrder" : "RuleTimeFormat");
            if (node.Dimension == "DAY_OF_WEEK" && values.Any(v => !PromotionRules.Weekdays.Contains(v!.Code)))
                Issue("RuleDay");
        }
    }

    internal static bool TryDates(IReadOnlyList<RuleValue?> values, out DateOnly from, out DateOnly to)
    {
        from = to = default;
        return values.Count == 2 && IsDate(values[0]?.Code, out from) && IsDate(values[1]?.Code, out to) && from <= to;
    }

    private static bool IsDate(string? code, out DateOnly value) =>
        DateOnly.TryParseExact(code, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    private static bool IsTime(string? code, out TimeOnly value) =>
        TimeOnly.TryParseExact(code, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    internal static bool TryTimes(IReadOnlyList<RuleValue?> values, out TimeOnly from, out TimeOnly to)
    {
        from = to = default;
        return values.Count == 2 && IsTime(values[0]?.Code, out from) && IsTime(values[1]?.Code, out to) && from <= to;
    }
}
