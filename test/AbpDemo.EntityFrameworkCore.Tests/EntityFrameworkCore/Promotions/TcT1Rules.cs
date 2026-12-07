using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp;
using Volo.Abp.AspNetCore.ExceptionHandling;
using Volo.Abp.Localization;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT1PromotionTests
{
    private const string FirstCondition = "$.root.children[0].children[0]";

    [Fact]
    public async Task T1_077_Not_with_one_child_is_preserved()
    {
        var draft = Draft("T1-077");
        draft.RuleTreeJson = Rule(new RuleNode("NOT", [Company()]));
        var root = ReadRoot(await SaveAndReadAsync(draft));
        var all = Assert.Single(root.Children!);
        var not = Assert.Single(all!.Children!);
        Assert.Equal("NOT", not!.Type);
        var condition = Assert.Single(not.Children!);
        Assert.Equal("COMPANY", condition!.Dimension);
        Assert.Equal("NPP1", Assert.Single(condition.Values!)!.Code);
    }

    [Theory]
    [InlineData("T1-078", 0)]
    [InlineData("T1-079", 2)]
    public async Task Not_requires_exactly_one_child(string tc, int count)
    {
        var children = new[] { Company(), Company("NPP2") }.Take(count).ToArray();
        await RejectRuleAsync(tc, Rule(new RuleNode("NOT", children)), "RuleGroupChildren", FirstCondition);
    }

    [Fact]
    public Task T1_080_Empty_nested_all_is_rejected() =>
        RejectRuleAsync("T1-080", Rule(Company(), new("ALL", [])), "RuleGroupChildren", "$.root.children[0].children[1]");

    [Fact]
    public Task T1_081_Empty_root_any_is_rejected() =>
        RejectRuleAsync("T1-081", Tree(new("ANY", [])), "RuleGroupChildren", "$.root");

    // Người dùng quyết 07/12/2026 «cảnh báo thôi»: để trống điều kiện vẫn lưu được, chỉ cảnh báo là áp cho mọi đơn.
    [Fact]
    public async Task T1_082_Empty_default_all_is_saved_with_an_every_order_warning()
    {
        using var culture = CultureHelper.Use("vi");
        var draft = Draft("T1-082");
        draft.RuleTreeJson = Rule();
        var root = ReadRoot(await SaveAndReadAsync(draft));
        var all = Assert.Single(root.Children!)!;
        Assert.Equal("ALL", all.Type);
        Assert.Empty(all.Children!);

        var check = await Programs.ValidateRuleAsync(new(PromotionType.D, draft.RuleTreeJson));

        Assert.True(check.IsValid);
        Assert.Equal("Chưa có điều kiện, sẽ áp cho mọi đơn.", Assert.Single(check.Warnings));
    }

    [Fact]
    public async Task T1_082_A_tree_with_a_condition_has_no_warning()
    {
        var check = await Programs.ValidateRuleAsync(new(PromotionType.D, Rule(Company())));

        Assert.True(check.IsValid);
        Assert.Empty(check.Warnings);
    }

    [Theory]
    [InlineData("DATE_RANGE", "2026-12-07", "2026-12-06")]
    [InlineData("TIME_OF_DAY", "08:30", "08:29")]
    public async Task Reversed_range_still_reports_the_order_not_the_format(string dimension, string first, string last)
    {
        using var culture = CultureHelper.Use("vi");

        var check = await Programs.ValidateRuleAsync(new(PromotionType.D, Range(dimension, [first, last])));

        var message = Assert.Single(check.Issues).Message;
        Assert.Contains("từ sớm đến muộn", message);
        Assert.DoesNotContain("định dạng", message);
    }

    [Theory]
    [InlineData("T1-083", 9)]
    [InlineData("T1-084", 10)]
    public async Task Supported_rule_depth_round_trips(string tc, int depth)
    {
        var draft = Draft(tc);
        draft.RuleTreeJson = DeepTree(depth);
        var node = ReadRoot(await SaveAndReadAsync(draft));
        Assert.Equal("ANY", node.Type);
        node = Assert.Single(node.Children!)!;
        for (var level = 2; level < depth; level++)
        {
            Assert.Equal("ALL", node.Type);
            node = Assert.Single(node.Children!)!;
        }
        Assert.Equal("PREDICATE", node.Type);
        Assert.Equal("COMPANY", node.Dimension);
        Assert.Equal("NPP1", Assert.Single(node.Values!)!.Code);
        Assert.Empty(node.Children ?? []);
    }

    [Fact]
    public Task T1_085_Leaf_at_depth_eleven_is_rejected() =>
        RejectRuleAsync("T1-085", DeepTree(11), "RuleDepth", "$.root" + string.Concat(Enumerable.Repeat(".children[0]", 10)));

    [Fact]
    public Task T1_086_Predicate_requires_dimension() =>
        RejectRuleAsync("T1-086", Rule(Company() with { Dimension = null }), "RuleDimension", FirstCondition);

    [Fact]
    public Task T1_087_Predicate_requires_operator() =>
        RejectRuleAsync("T1-087", Rule(Company() with { Operator = "" }), "RuleOperator", FirstCondition);

    [Fact]
    public Task T1_088_Predicate_requires_values() =>
        RejectRuleAsync("T1-088", Rule(Company() with { Values = [] }), "RuleValues", FirstCondition);

    [Fact]
    public Task T1_089_Value_requires_code_or_id() =>
        RejectRuleAsync("T1-089", Rule(Company() with { Values = [new(Id: "", Code: "")] }), "RuleValues", FirstCondition);

    [Fact]
    public Task T1_090_Match_requires_exactly_one_value() =>
        RejectRuleAsync("T1-090", Rule(Company() with { Operator = "MATCH", Values = [new(Code: "NPP1"), new(Code: "NPP2")] }),
            "RuleMatchValue", FirstCondition);

    [Fact]
    public Task T1_091_Customer_does_not_support_match() =>
        RejectRuleAsync("T1-091", Rule(Predicate("CUSTOMER", "KH001") with { Operator = "MATCH" }), "RuleOperator", FirstCondition);

    [Theory]
    [InlineData("T1-092", "DIM_T1_UNKNOWN", "NPP1", null, PromotionType.D)]
    [InlineData("T1-093", "PRODUCT", "SP001", "BASE", PromotionType.D)]
    [InlineData("T1-094", "PRODUCT_CLASS", "NGK", "BASE", PromotionType.D)]
    [InlineData("T1-095", "CUSTOMER_GROUP", "VIP", null, PromotionType.G)]
    public Task Unavailable_dimension_is_rejected(string tc, string dimension, string code, string? unit, PromotionType type) =>
        RejectRuleAsync(tc, Rule(Predicate(dimension, code, unit)), "RuleDimension", FirstCondition, type);

    [Fact]
    public Task T1_096_Product_group_requires_unit() =>
        RejectRuleAsync("T1-096", Rule(Predicate("PRODUCT_GROUP", "TET")), "RuleUom", FirstCondition);

    [Theory]
    [InlineData("T1-097", "2026-12-07")]
    [InlineData("T1-098", "2026-12-07", "2026-12-07", "2026-12-08")]
    [InlineData("T1-099", "2026-12-07", "2026-12-06")]
    public Task Invalid_date_range_is_rejected_at_the_leaf(string tc, params string[] values) =>
        RejectRuleAsync(tc, Range("DATE_RANGE", values), "RuleDateRange", FirstCondition);

    [Theory]
    [InlineData("T1-100", "DATE_RANGE", "2026-12-07")]
    [InlineData("T1-105", "TIME_OF_DAY", "08:30")]
    public async Task Equal_range_endpoints_are_preserved(string tc, string dimension, string value)
    {
        var draft = Draft(tc);
        draft.RuleTreeJson = Range(dimension, [value, value]);
        var root = ReadRoot(await SaveAndReadAsync(draft));
        var condition = Assert.Single(Assert.Single(root.Children!)!.Children!)!;
        Assert.Equal(dimension, condition.Dimension);
        Assert.Equal(new[] { value, value }, condition.Values!.Select(x => x!.Code));
    }

    [Theory]
    [InlineData("T1-101", "DATE_RANGE", "RuleDateRange", "07/12/2026", "2026-12-07", "yyyy-MM-dd")]
    [InlineData("T1-106", "TIME_OF_DAY", "RuleTimeRange", "8h30", "08:30", "HH:mm")]
    public async Task Malformed_endpoint_reports_a_format_error(string tc, string dimension, string code, string first, string last,
        string expectedFormat)
    {
        using var culture = CultureHelper.Use("vi");
        var rule = Range(dimension, [first, last]);
        var error = await RejectRuleAsync(tc, rule, code, FirstCondition);
        var message = GetRequiredService<IExceptionToErrorInfoConverter>().Convert(error, _ => { }).Message;
        Assert.NotNull(message);
        Assert.True(message.Contains("định dạng", StringComparison.OrdinalIgnoreCase)
            || message.Contains(expectedFormat, StringComparison.OrdinalIgnoreCase), message);
    }

    [Theory]
    [InlineData("T1-102", "08:30")]
    [InlineData("T1-103", "08:30", "08:30", "08:31")]
    [InlineData("T1-104", "08:30", "08:29")]
    public Task Invalid_time_range_is_rejected_at_the_leaf(string tc, params string[] values) =>
        RejectRuleAsync(tc, Range("TIME_OF_DAY", values), "RuleTimeRange", FirstCondition);

    [Fact]
    public Task T1_107_Unknown_weekday_is_rejected() =>
        RejectRuleAsync("T1-107", Rule(Predicate("DAY_OF_WEEK", "HOL")), "RuleDay", FirstCondition);

    [Fact]
    public Task T1_108_Must_have_requires_products() =>
        RejectRuleAsync("T1-108", Rule(new RuleNode("MUST_HAVE", Values: [])), "RuleValues", FirstCondition);

    [Theory]
    [InlineData("T1-109", null, "CHAI")]
    [InlineData("T1-110", 0, "CHAI")]
    [InlineData("T1-111", -1, "CHAI")]
    [InlineData("T1-112", 1, "")]
    public Task Must_have_requires_positive_quantity_and_unit(string tc, int? quantity, string unit) =>
        RejectRuleAsync(tc, Rule(new RuleNode("MUST_HAVE", Values: [new(Code: "SP001", Quantity: quantity, UomCode: unit)])),
            "RuleMustHave", FirstCondition);

    private async Task<BusinessException> RejectRuleAsync(string tc, string rule, string issue, string path,
        PromotionType type = PromotionType.D)
    {
        var draft = Draft(tc);
        draft.RuleTreeJson = rule;
        draft.PromotionType = type;
        if (type == PromotionType.G)
        {
            draft.ApplyFor = "P";
            draft.PromoBy = PromoBy.P;
            draft.Breaks[0].Discount = 10;
        }
        var exception = await RejectCreationAsync(draft, PromotionErrorCodes.Prefix + issue);
        Assert.Equal(path, exception.Data["Path"]);
        return exception;
    }

    private static RuleNode ReadRoot(PromotionDto program) =>
        JsonSerializer.Deserialize<RuleTree>(program.RuleTreeJson, PromotionRules.Json)!.Root!;

    private static string Range(string dimension, string[] values) =>
        Rule(new RuleNode("PREDICATE", Dimension: dimension, Operator: "IN",
            Values: values.Select(value => new RuleValue(Code: value)).ToArray()));

    private static string DeepTree(int depth)
    {
        var node = Company();
        for (var level = depth - 1; level >= 2; level--)
            node = new("ALL", [node]);
        return Tree(new("ANY", [node]));
    }
}
