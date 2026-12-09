using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Fact]
    public async Task Simulator_waits_for_the_gift_choice_and_saves_only_the_chosen_gift()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var draft = CartonDraft("SIM-GIFT", 10);
        draft.PopupToSelectFreeItem = true;
        draft.Breaks[0].FreeItems = [await FreeItemAsync("SP016", "GOI"), await FreeItemAsync("SP015", "HOP")];
        var program = await Programs.CreateAsync(draft);
        var order = await DrinkOrderAsync(25, 240_000, "THUNG");
        order.IncludeOpen = true;

        // Lời gọi cũ (không kèm lựa chọn) giữ cách cũ: cộng mọi hàng tặng, không có nhóm để chọn.
        var legacy = await Orders.SimulateAsync(order);
        Assert.Empty(legacy.GiftGroups);
        Assert.Equal(2, legacy.Lines.Count(x => x.IsFreeItem));

        // Màn thử tính luôn gửi kèm lựa chọn: chưa chọn thì chưa cộng quà, chương trình chờ chọn.
        order.GiftSelections = [];
        var pending = await Orders.SimulateAsync(order);
        Assert.True(pending.NeedsGiftSelection);
        var group = Assert.Single(pending.GiftGroups);
        Assert.True(group.ChooseOne);
        Assert.Equal(["Kẹo gừng", "Bánh quy bơ"], group.Options.Select(x => x.Product));
        Assert.DoesNotContain(pending.Lines, x => x.IsFreeItem);
        Assert.Equal(PromotionReason.GiftSelectionPending, Assert.Single(pending.Rejected, x => x.ProgramId == program.Id).Reason);

        var biscuit = group.Options[1].Id;
        order.GiftSelections = [new(group.BreakId, group.LineIdx, [biscuit])];
        var chosen = await Orders.SimulateAsync(order);
        Assert.False(chosen.NeedsGiftSelection);
        Assert.Equal([biscuit], Assert.Single(chosen.GiftGroups).Selected);
        var gift = Assert.Single(chosen.Lines, x => x.IsFreeItem);
        Assert.Equal(("SP015", 2m), (gift.ProductCode, gift.Quantity));

        // Lưu đơn từ màn thử tính: còn quà chưa chọn thì không lưu; đã chọn thì đơn chỉ có quà đã chọn.
        await MoveToAsync(program, PromotionStatus.Completed);
        order.IncludeOpen = false;
        order.GiftSelections = [];
        var blocked = await Assert.ThrowsAsync<BusinessException>(() => Orders.CreateAsync(order));
        Assert.Equal(PromotionErrorCodes.OrderGiftSelectionInvalid, blocked.Code);
        Assert.Equal(0, (await Orders.GetListAsync(new())).TotalCount);

        order.GiftSelections = [new(group.BreakId, group.LineIdx, [biscuit])];
        var saved = await Orders.CreateAsync(order);
        var savedGift = Assert.Single(saved.Lines, x => x.IsFreeItem);
        Assert.Equal(("SP015", 2m), (savedGift.ProductCode, savedGift.Quantity));
    }

    [Fact]
    public async Task Explanation_states_the_quantity_already_used_for_gifts()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await IsolateOffersAsync();
        var gift = CartonDraft("DEDUCT-GIFT", 10);
        gift.PromoPriorityOrder = 1;
        gift.DeductDiscountedAmountOfQuantity = true;
        gift.AutoAddFreeItem = true;
        gift.Breaks[0].FreeItems = [await FreeItemAsync("SP016", "GOI")];
        await Programs.CreateAsync(gift);
        var reached = CartonDraft("DEDUCT-FIVE", 5);
        reached.PromoBy = PromoBy.A;
        reached.Breaks[0].Discount = 10_000;
        reached.PromoPriorityOrder = 2;
        var five = await Programs.CreateAsync(reached);
        var missed = CartonDraft("DEDUCT-TEN", 10);
        missed.PromoBy = PromoBy.A;
        missed.Breaks[0].Discount = 10_000;
        missed.PromoPriorityOrder = 3;
        var ten = await Programs.CreateAsync(missed);

        Assert.Contains("số lượng đã dùng để nhận quà (số lần tặng × mức) cũng không được chương trình xét sau tính lại",
            await ExplainAsync(gift));
        var result = await SimulateAsync(await DrinkOrderAsync(25, 240_000, "THUNG"));

        var applied = Assert.Single(result.Applied, x => x.ProgramId == five.Id);
        // Câu dòng hàng nói số khách mua (25 thùng); câu sau nói 20 thùng đã dùng nên chỉ tính 5.
        Assert.Contains("Hàng đủ điều kiện: Trà chanh 350 ml 25 Thùng (6.000.000 ₫).", applied.Explanation);
        Assert.Contains("20 Thùng Trà chanh 350 ml đã dùng để nhận quà ở chương trình xét trước, nên chương trình này chỉ tính 5 Thùng",
            applied.Explanation);
        var rejected = Assert.Single(result.Rejected, x => x.ProgramId == ten.Id);
        Assert.Equal(PromotionReason.QuantityBelowBreakpoint, rejected.Reason);
        Assert.Contains("Đạt 5 Thùng, cần 10 Thùng", rejected.Explanation);
        Assert.Contains("Không tính 20 Thùng đã dùng để nhận quà ở chương trình xét trước.", rejected.Explanation);
    }

    // Chương trình nhóm, xét theo số thùng Trà chanh (SP001), một mức.
    private static SavePromotionDto CartonDraft(string code, decimal threshold)
    {
        var draft = Draft(code);
        draft.PromotionType = PromotionType.G;
        draft.PromoBy = PromoBy.Q;
        draft.BreakBy = BreakBy.Q;
        draft.RuleTreeJson = RuleJson(new("ALL", [Predicate("PRODUCT", ["SP001"], "THUNG")]));
        draft.Breaks = [new() { Description = $"Mua {threshold} thùng", BreakValue = threshold }];
        return draft;
    }

    private async Task<PromotionFreeItemDto> FreeItemAsync(string productCode, string unitCode)
    {
        var product = Assert.Single(await Lookups.GetProductsAsync(productCode), x => x.Code == productCode);
        var unit = Assert.Single(await Lookups.GetUnitsAsync(product.Id), x => x.Code == unitCode);
        return new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = 1 };
    }
}
