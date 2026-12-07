using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT1PromotionTests
{
    [Theory]
    [InlineData("T1-130", "   ")]
    [InlineData("T1-133", null)]
    public async Task Invalid_tier_description_is_rejected(string tc, string? description)
    {
        var draft = Draft(tc);
        draft.Breaks[0].Description = description ?? new string('ứ', 501);
        await RejectTierAsync(draft);
    }

    [Theory]
    [InlineData("T1-131", 499)]
    [InlineData("T1-132", 500)]
    public async Task Tier_description_round_trips(string tc, int length)
    {
        var draft = Draft(tc);
        draft.Breaks[0].Description = new string('ứ', length);
        var saved = Assert.Single((await SaveAndReadAsync(draft)).Breaks);
        Assert.Equal(1, saved.Idx);
        Assert.Equal(draft.Breaks[0].Description, saved.Description);
    }

    [Theory]
    [InlineData("T1-134", "-1")]
    [InlineData("T1-135", "0")]
    [InlineData("T1-137", "0.00001")]
    [InlineData("T1-139", "100000000000000.0000")]
    public async Task Invalid_break_value_is_rejected(string tc, string value)
    {
        var draft = Draft(tc);
        draft.Breaks[0].BreakValue = ParseNumber(value);
        await RejectTierAsync(draft);
    }

    [Theory]
    [InlineData("T1-136", "0.0001")]
    [InlineData("T1-138", "99999999999999.9999")]
    public async Task Break_value_round_trips_exactly(string tc, string value)
    {
        var draft = Draft(tc);
        var expected = ParseNumber(value);
        draft.Breaks[0].BreakValue = expected;
        Assert.Equal(expected, Assert.Single((await SaveAndReadAsync(draft)).Breaks).BreakValue);
    }

    [Theory]
    [InlineData("T1-140", PromoBy.A, "0")]
    [InlineData("T1-141", PromoBy.AQ, "0")]
    [InlineData("T1-142", PromoBy.P, "0")]
    [InlineData("T1-143", PromoBy.A, "-1")]
    [InlineData("T1-145", PromoBy.A, "0.001")]
    [InlineData("T1-148", PromoBy.P, "101")]
    public async Task Invalid_discount_is_rejected(string tc, PromoBy type, string discount)
    {
        var draft = Draft(tc);
        draft.PromoBy = type;
        draft.Breaks[0].Discount = ParseNumber(discount);
        if (type == PromoBy.AQ)
            draft.Breaks[0].FreeItems = [await GiftAsync()];
        await RejectTierAsync(draft);
    }

    [Theory]
    [InlineData("T1-144", PromoBy.A, "0.01")]
    [InlineData("T1-146", PromoBy.P, "99")]
    [InlineData("T1-147", PromoBy.P, "100")]
    public async Task Discount_round_trips(string tc, PromoBy type, string discount)
    {
        var draft = Draft(tc);
        var expected = ParseNumber(discount);
        draft.PromoBy = type;
        draft.Breaks[0].Discount = expected;
        Assert.Equal(expected, Assert.Single((await SaveAndReadAsync(draft)).Breaks).Discount);
    }

    [Fact]
    public async Task T1_149_Negative_maximum_count_is_rejected()
    {
        var draft = await GiftDraftAsync("T1-149", PromoBy.Q);
        draft.Breaks[0].MaxCount = -1;
        await RejectTierAsync(draft);
    }

    [Theory]
    [InlineData("T1-150", 0)]
    [InlineData("T1-151", 1)]
    public async Task Maximum_count_round_trips(string tc, int maxCount)
    {
        var draft = await GiftDraftAsync(tc, PromoBy.Q);
        draft.Breaks[0].MaxCount = maxCount;
        Assert.Equal(maxCount, Assert.Single((await SaveAndReadAsync(draft)).Breaks).MaxCount);
    }

    [Fact]
    public async Task T1_152_Negative_upper_limit_is_rejected()
    {
        var draft = Draft("T1-152");
        draft.Breaks[0].UpperLimit = -1;
        await RejectTierAsync(draft);
    }

    [Theory]
    [InlineData("T1-153", "0")]
    [InlineData("T1-154", "5000.25")]
    public async Task Upper_limit_round_trips(string tc, string upperLimit)
    {
        var draft = Draft(tc);
        var expected = ParseNumber(upperLimit);
        draft.Breaks[0].UpperLimit = expected;
        Assert.Equal(expected, Assert.Single((await SaveAndReadAsync(draft)).Breaks).UpperLimit);
    }

    [Theory]
    [InlineData("T1-158", PromoBy.Q)]
    [InlineData("T1-159", PromoBy.AQ)]
    public async Task Gift_promotion_requires_a_gift(string tc, PromoBy type)
    {
        var draft = Draft(tc);
        draft.PromoBy = type;
        if (type == PromoBy.Q)
            draft.Breaks[0].Discount = 0;
        await RejectTierAsync(draft, PromotionErrorCodes.PromotionBreakGiftRequired);
    }

    [Fact]
    public async Task T1_160_Every_quantity_tier_requires_a_gift()
    {
        var draft = await GiftDraftAsync("T1-160", PromoBy.Q);
        draft.Breaks.Add(new() { Description = "Mức 2", BreakValue = 200_000 });
        await RejectTierAsync(draft, PromotionErrorCodes.PromotionBreakGiftRequired, 2);
    }

    [Fact]
    public async Task T1_161_Gift_requires_a_product()
    {
        var draft = await GiftDraftAsync("T1-161", PromoBy.Q);
        draft.Breaks[0].FreeItems[0].ProductId = Guid.Empty;
        await RejectGiftAsync(draft);
    }

    [Fact]
    public async Task T1_162_Gift_requires_a_unit()
    {
        var draft = await GiftDraftAsync("T1-162", PromoBy.Q);
        draft.Breaks[0].FreeItems[0].UomId = Guid.Empty;
        await RejectGiftAsync(draft);
    }

    [Fact]
    public async Task T1_163_Gift_requires_a_unit_configured_for_its_product()
    {
        var draft = await GiftDraftAsync("T1-163", PromoBy.Q);
        var unit = await WithUnitOfWorkAsync(() => Repo<UnitOfMeasure>().GetAsync(x => x.Code == "LON"));
        draft.Breaks[0].FreeItems[0].UomId = unit.Id;
        await RejectGiftAsync(draft);
    }

    [Theory]
    [InlineData("T1-164", "-1")]
    [InlineData("T1-165", "0")]
    [InlineData("T1-167", "0.00001")]
    public async Task Invalid_gift_quantity_is_rejected(string tc, string quantity)
    {
        var draft = await GiftDraftAsync(tc, PromoBy.Q);
        draft.Breaks[0].FreeItems[0].Quantity = ParseNumber(quantity);
        await RejectGiftAsync(draft);
    }

    [Fact]
    public async Task T1_166_Smallest_positive_gift_quantity_round_trips()
    {
        var draft = await GiftDraftAsync("T1-166", PromoBy.Q);
        var expected = draft.Breaks[0].FreeItems[0];
        expected.Quantity = 0.0001m;
        var gift = Assert.Single(Assert.Single((await SaveAndReadAsync(draft)).Breaks).FreeItems);
        Assert.Equal((expected.ProductId, expected.UomId, 0.0001m), (gift.ProductId, gift.UomId, gift.Quantity));
    }

    [Fact]
    public async Task T1_168_Gift_location_must_belong_to_its_warehouse()
    {
        var draft = await GiftDraftAsync("T1-168", PromoBy.Q);
        var gift = draft.Breaks[0].FreeItems[0];
        var warehouse = Assert.Single(await Lookups.GetWarehousesAsync(gift.ProductId), x => x.Code == "KHO-NAM");
        var location = await WithUnitOfWorkAsync(() => Repo<WarehouseLocation>().GetAsync(x => x.Code == "KHO-BAC-A"));
        gift.WarehouseId = warehouse.Id;
        gift.WarehouseLocationId = location.Id;
        await RejectGiftAsync(draft);
    }

    [Fact]
    public async Task T1_169_Gift_requires_an_existing_warehouse_if_specified()
    {
        var draft = await GiftDraftAsync("T1-169", PromoBy.Q);
        draft.Breaks[0].FreeItems[0].WarehouseId = Guid.NewGuid();
        await RejectGiftAsync(draft);
    }

    [Theory]
    [InlineData("T1-187", "NS-QUA", 2026)]
    [InlineData("T1-188", "NS-TIEN", 2028)]
    public async Task Unsupported_or_expired_budget_is_rejected(string tc, string budgetCode, int year)
    {
        var draft = Draft(tc);
        var budget = await WithUnitOfWorkAsync(() => Repo<PromotionBudget>().GetAsync(x => x.Code == budgetCode));
        if (year == 2028)
            draft.FromDate = new DateOnly(2028, 1, 1);
        draft.Breaks[0].PromotionBudgetId = budget.Id;
        await RejectTierAsync(draft, PromotionErrorCodes.PromotionBreakBudget);
    }

    [Fact]
    public async Task T1_189_Open_budget_is_rejected()
    {
        var draft = Draft("T1-189");
        var budget = new PromotionBudget(Guid.NewGuid())
        {
            Code = "NS-T1-MO",
            Description = "Ngân sách đang mở",
            AllocateTo = BudgetAllocationTarget.Company,
            ApplyFor = BudgetUnit.Amount,
            Status = BudgetStatus.Open,
            FromDate = new DateOnly(2026, 1, 1),
            ToDate = new DateOnly(2027, 12, 31),
            TotalBudget = 100_000m,
            RemainingBudget = 100_000m
        };
        await WithUnitOfWorkAsync(() => Repo<PromotionBudget>().InsertAsync(budget));
        draft.Breaks[0].PromotionBudgetId = budget.Id;
        await RejectTierAsync(draft, PromotionErrorCodes.PromotionBreakBudget);
    }

    [Fact]
    public async Task T1_209_Zero_program_threshold_round_trips()
    {
        var draft = Draft("T1-209");
        draft.SuggestionThresholdType = ThresholdType.Quantity;
        draft.SuggestionThresholdValue = 0;
        Assert.Equal(0m, (await SaveAndReadAsync(draft)).SuggestionThresholdValue);
    }

    [Fact]
    public async Task T1_210_Negative_program_threshold_is_rejected()
    {
        var draft = Draft("T1-210");
        draft.SuggestionThresholdType = ThresholdType.Quantity;
        draft.SuggestionThresholdValue = -1;
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionThreshold);
    }

    [Fact]
    public async Task T1_216_Zero_tier_threshold_round_trips()
    {
        var draft = Draft("T1-216");
        draft.Breaks[0].SuggestedThresholdType = ThresholdType.Quantity;
        draft.Breaks[0].SuggestedThresholdValue = 0;
        Assert.Equal(0m, Assert.Single((await SaveAndReadAsync(draft)).Breaks).SuggestedThresholdValue);
    }

    [Fact]
    public async Task T1_217_Negative_tier_threshold_is_rejected()
    {
        var draft = Draft("T1-217");
        draft.Breaks[0].SuggestedThresholdType = ThresholdType.Quantity;
        draft.Breaks[0].SuggestedThresholdValue = -1;
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionThreshold);
    }

    private async Task RejectTierAsync(SavePromotionDto draft, string code = PromotionErrorCodes.PromotionBreakInvalid, int index = 1)
    {
        var error = await RejectCreationAsync(draft, code);
        Assert.Equal(index, error.Data["Idx"]);
    }

    private async Task RejectGiftAsync(SavePromotionDto draft)
    {
        var error = await RejectCreationAsync(draft, PromotionErrorCodes.PromotionGiftInvalid);
        Assert.Equal(1, error.Data["Tier"]);
        Assert.Equal(1, error.Data["Idx"]);
    }

    private async Task<SavePromotionDto> GiftDraftAsync(string code, PromoBy type)
    {
        var draft = Draft(code);
        draft.PromoBy = type;
        if (type == PromoBy.Q)
            draft.Breaks[0].Discount = 0;
        draft.Breaks[0].FreeItems = [await GiftAsync()];
        return draft;
    }

    private async Task<PromotionFreeItemDto> GiftAsync(string productCode = "SP001", string unitCode = "CHAI")
    {
        var product = Assert.Single(await Lookups.GetProductsAsync(productCode), x => x.Code == productCode);
        var unit = Assert.Single(await Lookups.GetUnitsAsync(product.Id), x => x.Code == unitCode);
        return new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = 1 };
    }

    private static decimal ParseNumber(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
