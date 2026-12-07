using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp.Localization;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Fact]
    public async Task T3_207_Explanation_keeps_nested_or_inside_and()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = Draft("T3-207");
        draft.RuleTreeJson = RuleJson(new("ALL", [
            Predicate("CUSTOMER_PRICE_CLASS", ["GOLD"]),
            new("ANY", [Predicate("PROMOTION_CHANNEL", ["WEB"]), new("NOT", [Predicate("TERRITORY", ["NAM"])])])
        ]));

        var text = await ExplainAsync(draft);
        Assert.Contains("Vàng và (Kênh đặt hàng là một trong Đặt hàng trực tuyến hoặc không thỏa điều kiện (Vùng miền là một trong Miền Nam))", text);
        Assert.DoesNotContain("GOLD", text);
        Assert.DoesNotContain("WEB", text);
    }

    [Fact]
    public async Task T3_208_Must_have_lists_each_product_quantity_and_unit()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = Draft("T3-208");
        draft.PromotionType = PromotionType.G;
        draft.RuleTreeJson = RuleJson(new("ALL", [
            new("MUST_HAVE", Values: [new(Code: "SP001", Quantity: 1, UomCode: "THUNG"),
                new(Code: "SP015", Quantity: 2, UomCode: "HOP")])
        ]));
        var text = await ExplainAsync(draft);
        Assert.Contains("đơn phải có ít nhất từng món sau: 1 Thùng Trà chanh 350 ml, 2 Hộp Bánh quy bơ", text);
        Assert.DoesNotContain("SP001", text);
        Assert.DoesNotContain("SP015", text);
    }

    [Fact]
    public async Task T3_210_Default_rule_does_not_imply_a_customer_or_product_filter()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var text = await ExplainAsync(Draft("T3-210"));
        Assert.Contains("không có điều kiện đối tượng bổ sung", text);
        Assert.DoesNotContain("Đơn hàng đủ điều kiện khi", text);
        Assert.DoesNotContain("đơn hàng đầu tiên", text);
        Assert.DoesNotContain("chưa từng hưởng", text);
        Assert.DoesNotContain("Trà chanh", text);
        Assert.DoesNotContain("Miền Nam", text);
        Assert.DoesNotContain("hạng Vàng", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task T3_212_Fixed_discount_uses_highest_tier_once()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var draft = Draft("T3-212");
        draft.Breaks = [new() { Description = "Mức 100 nghìn", BreakValue = 100_000, Discount = 10_000 },
            new() { Description = "Mức 300 nghìn", BreakValue = 300_000, Discount = 40_000 }];
        var text = await ExplainAsync(draft);
        Assert.Contains("Chiết khấu tính một lần theo mức cao nhất đạt được", text);
        Assert.Contains("300.000 ₫ thì giảm 40.000 ₫", text);

        var program = await Programs.CreateAsync(draft);
        var result = await SimulateAsync(await DrinkOrderAsync(70, 10_000));
        var award = Assert.Single(Assert.Single(result.Applied, x => x.ProgramId == program.Id).Awards);
        Assert.Equal((700_000m, 40_000m, 1m, 300_000m),
            (result.SubTotal, result.DiscountTotal, award.Times, award.Trace!.BreakValue));
    }

    [Fact]
    public async Task T3_213_Document_percent_uses_total_amount_after_quantity_gate()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var draft = Draft("T3-213");
        draft.PromoBy = PromoBy.P;
        draft.BreakBy = BreakBy.Q;
        draft.RuleTreeJson = RuleJson(new("ALL", [Predicate("PRODUCT_GROUP", ["TET"], "THUNG")]));
        draft.Breaks[0].BreakValue = 10;
        draft.Breaks[0].Discount = 5;
        var text = await ExplainAsync(draft);
        Assert.Contains("Mua từ 10 Thùng thì giảm 5%", text);
        Assert.Contains("Tính phần trăm trên tiền hàng cả đơn", text);

        var program = await Programs.CreateAsync(draft);
        var order = await DrinkOrderAsync(10, 216_000, "THUNG");
        order.Lines.Add(await OrderLineAsync("SP020", "KG", 1, 240_000));
        var result = await SimulateAsync(order);
        var applied = Assert.Single(result.Applied, x => x.ProgramId == program.Id);
        var award = Assert.Single(applied.Awards);
        Assert.Equal((2_400_000m, 120_000m, 10m, 2_400_000m),
            (result.SubTotal, award.Discount, award.Trace!.BasisValue, award.Trace.BasisAmount));
        Assert.Contains("5% × 2.400.000 ₫ = 120.000 ₫", applied.Explanation);
    }

    [Fact]
    public async Task T3_214_Percent_discount_declares_and_respects_cap()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var draft = Draft("T3-214");
        draft.PromoBy = PromoBy.P;
        draft.Breaks[0].Discount = 20;
        draft.Breaks[0].UpperLimit = 300_000;
        var text = await ExplainAsync(draft);
        Assert.Contains("giảm 20%", text);
        Assert.Contains("tiền giảm tối đa 300.000 ₫", text);

        var program = await Programs.CreateAsync(draft);
        var result = await SimulateAsync(await DrinkOrderAsync(10, 240_000, "THUNG"));
        var applied = Assert.Single(result.Applied, x => x.ProgramId == program.Id);
        Assert.Equal(300_000m, Assert.Single(applied.Awards).Discount);
        Assert.Contains("20% × 2.400.000 ₫ = 480.000 ₫, vượt trần nên chỉ giảm 300.000 ₫", applied.Explanation);
    }

    [Fact]
    public async Task T3_215_Gifts_apply_from_highest_tier_to_the_remainder()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync("TET27-THUNG");
        var program = await FindProgramAsync("TET27-THUNG");
        var text = await ExplainAsync(program);
        Assert.Contains("từ mức cao xuống", text);
        Assert.Contains("Phần còn lại tiếp tục được xét ở mức thấp hơn", text);
        Assert.Contains("10 Thùng thì mỗi lần tặng 1 Thùng Trà chanh 350 ml", text);
        Assert.Contains("5 Thùng thì mỗi lần tặng 6 Chai Trà chanh 350 ml", text);

        var result = await SimulateAsync(await DrinkOrderAsync(15, 240_000, "THUNG"));
        var applied = Assert.Single(result.Applied, x => x.ProgramId == program.Id);
        Assert.Equal(new[] { (10m, 1m, 1m), (5m, 1m, 6m) }, applied.Awards.Select(a =>
            (a.Trace!.BreakValue, a.Times, Assert.Single(a.Gifts).Quantity)));
        Assert.Contains("tặng 1 Thùng Trà chanh 350 ml", applied.Explanation);
        Assert.Contains("tặng 6 Chai Trà chanh 350 ml", applied.Explanation);
    }

    [Fact]
    public async Task T3_216_Gift_max_count_limits_the_calculated_multiplier()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var seed = await FindProgramAsync("TET27-THUNG");
        var draft = await Programs.GetDuplicateAsync(seed.Id);
        draft.Code = "T3-216";
        draft.FromDate = TestDate;
        draft.PromoEndDate = false;
        draft.Breaks = [Assert.Single(draft.Breaks, tier => tier.BreakValue == 10)];
        draft.Breaks[0].Idx = 1;
        draft.Breaks[0].MaxCount = 2;
        Assert.Contains("tối đa 2 lần tặng ở mức này", await ExplainAsync(draft));

        var program = await Programs.CreateAsync(draft);
        var result = await SimulateAsync(await DrinkOrderAsync(30, 240_000, "THUNG"));
        var applied = Assert.Single(result.Applied, x => x.ProgramId == program.Id);
        var award = Assert.Single(applied.Awards);
        Assert.Equal((30m, 10m, 2m, 2m),
            (award.Trace!.RemainingBeforeTier, award.Trace.BreakValue, award.Times, Assert.Single(award.Gifts).Quantity));
        Assert.Contains("tặng 2 Thùng Trà chanh 350 ml", applied.Explanation);
    }

    [Fact]
    public async Task T3_217_Combo_counts_discount_once_and_multiplies_only_gifts()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync("TET27-COMBO");
        var combo = await FindProgramAsync("TET27-COMBO");
        var text = await ExplainAsync(combo);
        Assert.Contains("Chiết khấu tính một lần", text);
        Assert.Contains("giảm 15.000 ₫, mỗi lần tặng 1 Gói Kẹo gừng", text);

        var result = await SimulateAsync(await ComboOrderAsync());
        var applied = Assert.Single(result.Applied, x => x.ProgramId == combo.Id);
        var award = Assert.Single(applied.Awards);
        Assert.Equal((300_000m, 15_000m, 2m, 2m),
            (result.SubTotal, result.DiscountTotal, award.Trace!.GiftTimes, Assert.Single(award.Gifts).Quantity));
        Assert.Contains("2 lần tặng (mỗi 150.000 ₫): tặng 2 Gói Kẹo gừng", applied.Explanation);
    }

    [Theory]
    [InlineData("T3-218", PromotionType.L, 0, "riêng cho từng dòng hàng đủ điều kiện")]
    [InlineData("T3-219", PromotionType.G, 13_000, "Gộp các dòng hàng đủ điều kiện")]
    public async Task T3_Explanation_and_engine_agree_on_line_or_group_basis(
        string tc, PromotionType type, int discount, string description)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var draft = Draft(tc);
        draft.PromotionType = type;
        draft.PromoBy = PromoBy.P;
        draft.RuleTreeJson = RuleJson(new("ALL", [Predicate("PRODUCT", ["SP001"], "BASE")]));
        draft.Breaks[0].BreakValue = 100_000;
        draft.Breaks[0].Discount = 10;
        Assert.Contains(description, await ExplainAsync(draft));
        var program = await Programs.CreateAsync(draft);
        var input = await DrinkOrderAsync(7, 10_000);
        input.Lines.Add(await OrderLineAsync("SP001", "CHAI", 6, 10_000));

        var result = await SimulateAsync(input);
        Assert.Equal(130_000m, result.SubTotal);
        Assert.Equal(discount, result.DiscountTotal);
        if (discount > 0)
            Assert.Contains("10% × 130.000 ₫ = 13.000 ₫", Assert.Single(result.Applied, x => x.ProgramId == program.Id).Explanation);
        else
            Assert.DoesNotContain(result.Applied, x => x.ProgramId == program.Id);
    }

    [Theory]
    [InlineData("T3-221", true, "đơn hàng đầu tiên của khách", "chưa từng hưởng chương trình này")]
    [InlineData("T3-222", false, "chưa từng hưởng chương trình này", "đơn hàng đầu tiên của khách")]
    public async Task T3_Explanation_distinguishes_first_order_and_first_promotion(
        string tc, bool firstOrder, string expected, string forbidden)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = Draft(tc);
        draft.FirstOrderByCustomer = firstOrder;
        draft.FirstOrderByPromoProgram = !firstOrder;

        var text = await ExplainAsync(draft);
        Assert.Contains("Chỉ áp dụng", text);
        Assert.Contains(expected, text);
        Assert.DoesNotContain(forbidden, text);
    }

    [Fact]
    public async Task T3_223_Stacking_is_limited_to_compatible_programs()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = Draft("T3-223");
        draft.SelectionMode = SelectionMode.Stack;
        var text = await ExplainAsync(draft);
        Assert.Contains("có thể cộng dồn với các chương trình tương thích", text);
        Assert.DoesNotContain("cộng dồn với mọi", text);
        Assert.DoesNotContain("chỉ áp dụng chương trình", text);
    }

    [Fact]
    public async Task T3_224_Best_deal_includes_catalog_gift_value()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var a = Draft("T3-224-A");
        a.SelectionMode = SelectionMode.BestDeal;
        a.Breaks[0].BreakValue = 300_000;
        a.Breaks[0].Discount = 40_000;
        var first = await Programs.CreateAsync(a);

        var seed = await FindProgramAsync("TET27-COMBO");
        var b = await Programs.GetDuplicateAsync(seed.Id);
        b.Code = "T3-224-B";
        b.FromDate = TestDate;
        b.PromoEndDate = false;
        b.SelectionMode = SelectionMode.BestDeal;
        b.Breaks[0].BreakValue = 300_000;
        b.Breaks[0].Discount = 30_000;
        var second = await Programs.CreateAsync(b);

        Assert.Contains("chỉ áp dụng chương trình có tổng lợi ích cao nhất, tính cả giá trị hàng tặng", await ExplainAsync(b));
        var result = await SimulateAsync(await ComboOrderAsync());
        var winner = Assert.Single(result.Applied);
        Assert.Equal(second.Id, winner.ProgramId);
        Assert.Contains(result.Rejected, x => x.ProgramId == first.Id && x.Reason == PromotionReason.NotBestDeal);
        var award = Assert.Single(winner.Awards);
        var gift = Assert.Single(award.Gifts);
        var ginger = Assert.Single(await Lookups.GetProductsAsync("SP016"));
        Assert.Equal((ginger.Id!.Value, 1m, (decimal?)19_000), (gift.ProductId, gift.Quantity, ginger.Price));
        Assert.Equal(49_000m, award.Discount + gift.Quantity * ginger.Price!.Value);
    }

    [Fact]
    public async Task T3_225_Exclusive_group_allows_only_the_highest_benefit()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var a = Draft("T3-225-A");
        var b = Draft("T3-225-B");
        a.ExclusivityGroupCode = b.ExclusivityGroupCode = "T3-GROUP";
        b.Breaks[0].Discount = 40_000;
        await Programs.CreateAsync(a);
        var winner = await Programs.CreateAsync(b);
        var text = await ExplainAsync(a);
        Assert.Contains("Trong cùng nhóm loại trừ, chỉ áp dụng chương trình có tổng lợi ích cao nhất", text);
        Assert.Contains("cộng dồn với các chương trình tương thích", text);

        var result = await SimulateAsync(await DrinkOrderAsync(40, 10_000));
        Assert.Equal(winner.Id, Assert.Single(result.Applied).ProgramId);
    }

    [Fact]
    public async Task T3_226_Explicit_exclusion_displays_full_program_name()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var excluded = await FindProgramAsync("TET27-VANG");
        var draft = Draft("T3-226");
        draft.ExcludedPromotionIds = [excluded.Id];
        var text = await ExplainAsync(draft);
        Assert.Contains("Không áp dụng cùng các chương trình Tết 2027 · Ưu đãi đơn hàng khách hạng Vàng.", text);
        Assert.DoesNotContain(excluded.Code, text);
        Assert.DoesNotContain(excluded.Id.ToString(), text);
    }

    [Fact]
    public async Task T3_227_Apply_only_has_same_promotion_type_scope()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = Draft("T3-227");
        draft.PromotionType = PromotionType.L;
        draft.RuleTreeJson = RuleJson(new("ALL", [Predicate("PRODUCT", ["SP001"], "BASE")]));
        draft.ApplyOnlyThisPromo = true;

        var text = await ExplainAsync(draft);
        Assert.Contains("được xét trước các chương trình cùng loại và không cộng dồn với chúng", text);
        Assert.DoesNotContain("không cộng dồn với mọi", text);
    }

    [Fact]
    public async Task T3_228_Subsequent_promotion_uses_amount_after_preceding_discount()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var first = Draft("T3-228-A");
        first.DeductDiscountedAmountOfQuantity = true;
        first.PromoPriorityOrder = 1;
        await Programs.CreateAsync(first);
        var second = Draft("T3-228-B");
        second.PromoBy = PromoBy.P;
        second.Breaks[0].Discount = 10;
        var next = await Programs.CreateAsync(second);

        Assert.Contains("Chương trình xét sau dùng thành tiền đã trừ khoản giảm của chương trình này", await ExplainAsync(first));
        var result = await SimulateAsync(await DrinkOrderAsync(40, 10_000));
        var applied = Assert.Single(result.Applied, x => x.ProgramId == next.Id);
        Assert.Equal(370_000m, Assert.Single(applied.Awards).Trace!.BasisAmount);
        Assert.Contains("từ 400.000 ₫ còn 370.000 ₫", applied.Explanation);
    }

    private async Task<string> ExplainAsync(SavePromotionDto draft)
    {
        using var culture = CultureHelper.Use("vi");
        return (await Programs.ExplainAsync(draft)).Text;
    }

    private async Task<PromotionSimulationDto> SimulateAsync(SalesOrderInput order)
    {
        using var culture = CultureHelper.Use("vi");
        order.IncludeOpen = true;
        return await Orders.SimulateAsync(order);
    }

    private async Task<SalesOrderInput> ComboOrderAsync()
    {
        var order = await DrinkOrderAsync(20, 10_000);
        order.Lines.Add(await OrderLineAsync("SP015", "HOP", 2, 50_000));
        return order;
    }
}
