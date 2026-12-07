using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Modularity;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT4OrderFlow : TcT4OrderFlowBase<AbpDemoEntityFrameworkCoreTestModule>
{
    [Fact]
    public async Task T4_148_Saving_a_draft_does_not_consume_the_quoted_budget()
    {
        var offer = await ConfigureDiscountAsync();
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var preview = await Orders.PreviewAsync(input);
        Assert.Equal(30_000m, preview.Simulation.DiscountTotal);

        var draft = await SaveAsync(input);
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(draft.Header.Id)).Header.Status);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((0m, 100_000m), (budget.Budget.Used, budget.Budget.Remaining));
        Assert.Empty(budget.History);
    }

    [Fact]
    public async Task T4_149_Saving_a_draft_does_not_reserve_the_quoted_gift()
    {
        var offer = await ConfigureGiftAsync(chooseOne: false);
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        var preview = await Orders.PreviewAsync(input);
        Assert.Equal(("SP002", "LOC", 1m), Gift(Assert.Single(preview.Simulation.Lines, x => x.IsFreeItem)));

        var draft = await SaveAsync(input);
        Assert.Equal(SalesOrderStatus.Draft, draft.Header.Status);
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
    }

    [Fact]
    public async Task T4_150_Cancelling_a_draft_creates_no_budget_return()
    {
        var offer = await ConfigureDiscountAsync();
        var draft = await SaveAsync(await InputAsync("SP015", "HOP", 1, 400_000));

        await Orders.CancelAsync(draft.Header.Id, draft.ConcurrencyStamp);

        var saved = await Orders.GetAsync(draft.Header.Id);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal(SalesOrderStatus.Cancelled, saved.Header.Status);
        Assert.Equal((0m, 100_000m), (budget.Budget.Used, budget.Budget.Remaining));
        Assert.Empty(budget.History);
        Assert.Empty(saved.Logs);
    }

    [Fact]
    public async Task T4_151_Deleted_draft_disappears_from_order_search()
    {
        var draft = await SaveAsync(await InputAsync("SP015", "HOP", 1, 400_000));
        var search = new SalesOrderListInput { Search = draft.Header.OrderNo };
        Assert.Equal(draft.Header.Id, Assert.Single((await Orders.GetListAsync(search)).Items).Id);

        await Orders.DeleteDraftAsync(draft.Header.Id, draft.ConcurrencyStamp!);

        Assert.Empty((await Orders.GetListAsync(search)).Items);
    }

    [Fact]
    public async Task T4_152_Confirmed_order_cannot_be_deleted_as_a_draft()
    {
        await ConfigureDiscountAsync();
        var order = await ConfirmAsync(await InputAsync("SP015", "HOP", 1, 400_000));

        await AssertOrderChangedAsync(() => Orders.DeleteDraftAsync(order.Header.Id, order.ConcurrencyStamp!));

        Assert.Equal(SalesOrderStatus.Confirmed, (await Orders.GetAsync(order.Header.Id)).Header.Status);
    }

    [Fact]
    public async Task T4_154_Duplicating_an_order_keeps_one_original_budget_entry()
    {
        var offer = await ConfigureDiscountAsync();
        var source = await ConfirmAsync(await InputAsync("SP015", "HOP", 1, 400_000));

        var copy = await Orders.DuplicateAsync(source.Header.Id, Guid.NewGuid());

        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal(SalesOrderStatus.Draft, copy.Header.Status);
        Assert.Empty(copy.Discounts);
        Assert.Equal((source.Header.OrderNo, 30_000m), Usage(Assert.Single(budget.History)));
        Assert.Equal(70_000m, budget.Budget.Remaining);
    }

    [Fact]
    public async Task T4_156_Cancelled_order_lines_are_read_only()
    {
        await ConfigureDiscountAsync();
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var order = await ConfirmAsync(input);
        var cancelled = await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);
        input.Order.Lines[0].Quantity = 2;

        await AssertOrderChangedAsync(() => Orders.SaveDraftAsync(order.Header.Id,
            new() { Preview = input, ConcurrencyStamp = cancelled.ConcurrencyStamp }));

        var saved = await Orders.GetAsync(order.Header.Id);
        Assert.Equal(SalesOrderStatus.Cancelled, saved.Header.Status);
        Assert.Equal(1m, Assert.Single(saved.Lines).Quantity);
    }

    [Fact]
    public async Task T4_157_Confirmation_persists_the_reviewed_totals()
    {
        await ConfigureDiscountAsync();
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        var expected = (400_000m, 30_000m, 370_000m);
        Assert.Equal(expected, (quote.Simulation.SubTotal, quote.Simulation.DiscountTotal, quote.Simulation.NetTotal));

        var confirmation = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));

        Assert.NotNull(confirmation.Order);
        var persisted = (await Orders.GetAsync(draft.Header.Id)).Header;
        Assert.Equal(SalesOrderStatus.Confirmed, persisted.Status);
        Assert.Equal(expected, (persisted.SubTotal, persisted.DiscountTotal, persisted.NetTotal));
        Assert.Single((await Orders.GetListAsync(new() { Status = SalesOrderStatus.Confirmed })).Items);
    }

    [Fact]
    public async Task T4_159_Exhausted_budget_returns_a_new_quote_and_keeps_the_draft()
    {
        var offer = await ConfigureDiscountAsync(30_000m);
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Equal(370_000m, quote.Simulation.NetTotal);

        var winner = await ConfirmAsync(input);
        var response = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));

        Assert.Null(response.Order);
        Assert.NotNull(response.Review);
        Assert.Equal(400_000m, response.Review.Simulation.NetTotal);
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(draft.Header.Id)).Header.Status);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal(0m, budget.Budget.Remaining);
        Assert.Equal((winner.Header.OrderNo, 30_000m), Usage(Assert.Single(budget.History)));
    }

    [Fact]
    public async Task T4_160_Pending_approval_promotion_does_not_discount_an_actual_order()
    {
        var offer = await ConfigureDiscountAsync(pendingApproval: true);
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        input.Order.IncludeOpen = true;

        var order = await ConfirmAsync(input);

        Assert.Equal((0m, 400_000m), (order.Header.DiscountTotal, order.Header.NetTotal));
        Assert.DoesNotContain(order.Discounts, x => x.PromotionBreakId == offer.BreakId);
    }

    [Fact]
    public async Task T4_161_Engine_failure_keeps_the_order_and_records_a_warning()
    {
        var offer = await ConfigureGiftAsync(chooseOne: false, paidUnit: "CHAI",
            giftBreak: 1, validFrom: new DateOnly(2026, 12, 16), bestDeal: true);
        var input = await InputAsync("SP001", "CHAI", 1, 10_000);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Empty(quote.Simulation.Applied);

        await BreakEngineAsync();

        // Người dùng quyết cách xác nhận khi engine lỗi: lần một chỉ hiện cảnh báo, lần hai mới xác nhận.
        var first = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));
        Assert.Null(first.Order);
        Assert.True(first.Review!.CalculationFailed);
        Assert.Equal(PromotionReason.ConfigurationError, Assert.Single(first.Review.Simulation.Warnings).Reason);
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(draft.Header.Id)).Header.Status);

        var confirmation = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, first.Review));

        Assert.NotNull(confirmation.Order);
        var saved = await Orders.GetAsync(draft.Header.Id);
        Assert.Equal(SalesOrderStatus.Confirmed, saved.Header.Status);
        Assert.Equal((10_000m, 0m), (saved.Header.SubTotal, saved.Header.DiscountTotal));
        using var log = JsonDocument.Parse(Assert.Single(saved.Logs).RawJson);
        var warning = Assert.Single(log.RootElement.GetProperty("result").GetProperty("warnings").EnumerateArray());
        Assert.Equal((int)PromotionReason.ConfigurationError, warning.GetProperty("reason").GetInt32());
        Assert.Equal(10m, (await Budgets.GetAsync(offer.BudgetId)).Budget.Remaining);
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
    }

    [Fact]
    public async Task T4_161_Engine_failure_saves_a_draft_and_still_needs_a_second_confirmation()
    {
        var offer = await ConfigureGiftAsync(chooseOne: false, paidUnit: "CHAI",
            giftBreak: 1, validFrom: new DateOnly(2026, 12, 16), bestDeal: true);
        var input = await InputAsync("SP001", "CHAI", 1, 10_000);
        await BreakEngineAsync();

        var draft = await SaveAsync(input);
        var seen = await Orders.PreviewAsync(input);
        Assert.Equal(SalesOrderStatus.Draft, draft.Header.Status);
        Assert.True(seen.CalculationFailed);
        Assert.Empty(seen.Suggestions);

        // Màn hình đã hiện sẵn kết quả lỗi thì lần bấm đầu vẫn chỉ cảnh báo.
        var first = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, seen));
        Assert.Null(first.Order);

        // Lựa chọn quà còn sót từ trước không được làm kẹt lần xác nhận thứ hai.
        input.GiftSelections = [new(offer.BreakId, null, [offer.FirstGiftId])];
        var second = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, first.Review!));

        Assert.Equal(SalesOrderStatus.Confirmed, second.Order?.Header.Status);
        Assert.Empty(second.Order!.Discounts);
        Assert.DoesNotContain(second.Order.Lines, x => x.IsFreeItem);
        Assert.Equal(10m, (await Budgets.GetAsync(offer.BudgetId)).Budget.Remaining);
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
    }

    // Xếp hạng ưu đãi nhân giá hàng tặng với 6 đơn vị cơ sở: đặt giá cực lớn để phép nhân đó tràn số.
    private Task BreakEngineAsync() => WithUnitOfWorkAsync(async () =>
    {
        var program = await Repo<PromotionProgram>().GetAsync(x => x.Code == "T4-QUA");
        program.FromDate = new(2026, 12, 1);
        await Repo<PromotionProgram>().UpdateAsync(program);
        var product = await Repo<Product>().GetAsync(x => x.Code == "SP002");
        product.SalesPrice = decimal.MaxValue;
        await Repo<Product>().UpdateAsync(product);
        var competingOffer = new PromotionProgram(Guid.NewGuid())
        {
            Code = "T4-SO-SANH", Description = "Ưu đãi để xếp hạng", PromotionType = PromotionType.D,
            PromoBy = PromoBy.A, BreakBy = BreakBy.A, FromDate = new(2026, 12, 1),
            SelectionMode = SelectionMode.BestDeal
        };
        competingOffer.Complete();
        await Repo<PromotionProgram>().InsertAsync(competingOffer);
        await Repo<PromotionBreak>().InsertAsync(new(Guid.NewGuid())
        {
            PromotionProgramId = competingOffer.Id, Idx = 1, Description = "Mức để xếp hạng",
            BreakValue = 1m, Discount = 1m
        });
    });

    [Fact]
    public async Task T4_162_Cancellation_refunds_the_original_charge_after_the_offer_changes()
    {
        var offer = await ConfigureDiscountAsync();
        var order = await ConfirmAsync(await InputAsync("SP015", "HOP", 1, 400_000));
        var charged = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((70_000m, 70_000m), (charged.Budget.Remaining, Assert.Single(charged.Allocations).Remaining));
        await WithUnitOfWorkAsync(async () =>
        {
            var tier = await Repo<PromotionBreak>().GetAsync(offer.BreakId);
            tier.Discount = 20_000m;
            await Repo<PromotionBreak>().UpdateAsync(tier);
        });

        await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);

        var refunded = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((100_000m, 100_000m), (refunded.Budget.Remaining, Assert.Single(refunded.Allocations).Remaining));
        Assert.Equal((30_000m, SalesOrderStatus.Cancelled),
            (Assert.Single(refunded.History).Cost, Assert.Single(refunded.History).Status));
    }

    [Fact]
    public async Task T4_163_Cancellation_restores_six_base_units_per_gift_pack()
    {
        var offer = await ConfigureGiftAsync(chooseOne: false);
        var order = await ConfirmAsync(await InputAsync("SP001", "THUNG", 10, 240_000));
        Assert.Equal(("SP002", "LOC", 2m), Gift(Assert.Single(order.Lines, x => x.IsFreeItem)));
        Assert.Equal(0m, await StockAsync(offer.WarehouseId, "SP002"));

        await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);

        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
    }

    [Fact]
    public async Task T4_165_A_stale_editor_cannot_overwrite_a_newer_quantity()
    {
        var draft = await SaveAsync(await InputAsync("SP001", "CHAI", 1, 10_000));
        var editorA = await Orders.GetAsync(draft.Header.Id);
        var editorB = await Orders.GetAsync(draft.Header.Id);
        var inputA = await InputAsync("SP001", "CHAI", 2, 10_000);
        var inputB = await InputAsync("SP001", "CHAI", 3, 10_000);

        await Orders.SaveDraftAsync(draft.Header.Id, new() { Preview = inputA, ConcurrencyStamp = editorA.ConcurrencyStamp });
        await AssertOrderChangedAsync(() => Orders.SaveDraftAsync(draft.Header.Id,
            new() { Preview = inputB, ConcurrencyStamp = editorB.ConcurrencyStamp }));

        Assert.Equal(2m, Assert.Single((await Orders.GetAsync(draft.Header.Id)).Lines).Quantity);
    }

    [Fact]
    public async Task T4_177_A_2000_character_note_round_trips()
    {
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        input.Order.Note = new string('A', 2_000);

        var draft = await SaveAsync(input);

        Assert.Equal(input.Order.Note, (await Orders.GetAsync(draft.Header.Id)).Note);
    }

    [Fact]
    public async Task T4_179_Cancelled_order_cannot_be_confirmed_again()
    {
        var offer = await ConfigureDiscountAsync();
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var order = await ConfirmAsync(input);
        var cancelled = await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);
        var quote = await Orders.PreviewAsync(input);

        await AssertOrderChangedAsync(() => Orders.ConfirmOrderAsync(order.Header.Id, Confirmation(cancelled, input, quote)));

        Assert.Equal(SalesOrderStatus.Cancelled, (await Orders.GetAsync(order.Header.Id)).Header.Status);
        Assert.Equal(100_000m, (await Budgets.GetAsync(offer.BudgetId)).Budget.Remaining);
    }

    [Theory]
    [InlineData("T4-209", false)]
    [InlineData("T4-211", true)]
    public async Task Confirm_rejects_an_invalid_popup_selection(string tc, bool selectBoth)
    {
        var offer = await ConfigureGiftAsync();
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        var group = Assert.Single(quote.GiftGroups);
        Assert.True(group.ChooseOne);
        Assert.Equal(2, group.Options.Count(x => x.CanSelect));
        var id = await WithUnitOfWorkAsync(async () => (await Repo<Product>().GetAsync(x => x.Code == "SP004")).Id);
        var invalidIds = selectBoth ? new[] { offer.FirstGiftId, offer.SecondGiftId } : new[] { id };
        input.GiftSelections = [new(group.BreakId, group.LineIdx, invalidIds)];

        var response = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));

        Assert.True(response.Order is null, $"{tc} should reject the requested gift selection.");
        Assert.True(response.Review?.NeedsGiftSelection);
        var saved = await Orders.GetAsync(draft.Header.Id);
        Assert.Equal(SalesOrderStatus.Draft, saved.Header.Status);
        Assert.DoesNotContain(saved.Lines, x => x.IsFreeItem);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal(10m, budget.Budget.Remaining);
        Assert.Empty(budget.History);
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP003"));
        Assert.Equal(500m, await StockAsync(offer.WarehouseId, "SP004"));
    }

    [Fact]
    public async Task T4_210_Extra_quantity_in_the_request_cannot_override_the_server_award()
    {
        var offer = await ConfigureGiftAsync();
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        await SelectGiftAsync(input, offer.SecondGiftId);
        var quote = await Orders.PreviewAsync(input);
        var draft = await SaveAsync(input);
        var group = Assert.Single(input.GiftSelections);
        var payload = JsonSerializer.Serialize(new
        {
            preview = new
            {
                order = input.Order,
                giftSelections = new[] { new { group.BreakId, group.LineIdx, group.ItemIds, quantity = 999 } }
            },
            reviewToken = quote.ReviewToken,
            concurrencyStamp = draft.ConcurrencyStamp
        }, PromotionRules.Json);
        var request = JsonSerializer.Deserialize<SalesOrderWriteInput>(payload, PromotionRules.Json)!;

        var confirmed = await Orders.ConfirmOrderAsync(draft.Header.Id, request);

        Assert.NotNull(confirmed.Order);
        Assert.Equal(("SP003", "LON", 2m), Gift(Assert.Single(confirmed.Order.Lines, x => x.IsFreeItem)));
        var saved = await Orders.GetAsync(draft.Header.Id);
        Assert.Equal(("SP003", "LON", 2m), Gift(Assert.Single(saved.Lines, x => x.IsFreeItem)));
        Assert.Equal(2m, Assert.Single(saved.Discounts).BudgetCost);
        Assert.Equal(2m, Assert.Single((await Budgets.GetAsync(offer.BudgetId)).History).Cost);
        Assert.Equal(10m, await StockAsync(offer.WarehouseId, "SP003"));
    }

    [Fact]
    public async Task T4_213_Popup_budget_charges_only_the_selected_item_at_the_exact_limit()
    {
        var offer = await ConfigureGiftAsync(total: 1);
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        await SelectGiftAsync(input, offer.FirstGiftId);

        var order = await ConfirmAsync(input);

        Assert.Equal(("SP002", "LOC", 1m), Gift(Assert.Single(order.Lines, x => x.IsFreeItem)));
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((1m, 0m), (budget.Budget.Used, budget.Budget.Remaining));
    }

    [Fact]
    public async Task T4_214_Only_the_selected_gift_reduces_inventory()
    {
        var offer = await ConfigureGiftAsync();
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        await SelectGiftAsync(input, offer.FirstGiftId);

        await ConfirmAsync(input);

        Assert.Equal(6m, await StockAsync(offer.WarehouseId, "SP002"));
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP003"));
    }

    [Fact]
    public async Task T4_215_Declining_the_gift_preserves_the_combined_offer_cash_discount()
    {
        await ConfigureGiftAsync(chooseOne: false, combinedDiscount: true);
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var group = Assert.Single((await Orders.PreviewAsync(input)).GiftGroups);
        Assert.False(group.ChooseOne);
        Assert.True(Assert.Single(group.Options).CanSelect);
        input.GiftSelections = [new(group.BreakId, group.LineIdx, [])];

        var order = await ConfirmAsync(input);

        Assert.Equal((30_000m, 370_000m), (order.Header.DiscountTotal, order.Header.NetTotal));
        Assert.DoesNotContain(order.Lines, x => x.IsFreeItem);
    }

    [Fact]
    public async Task T4_216_Stale_gift_choice_requires_review_without_substituting_another_gift()
    {
        var offer = await ConfigureGiftAsync(firstStock: 6);
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        await SelectGiftAsync(input, offer.FirstGiftId);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Equal(("SP002", "LOC", 1m), Gift(Assert.Single(quote.Simulation.Lines, x => x.IsFreeItem)));
        await SetStockAsync(offer.WarehouseId, "SP002", 0);

        var response = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));

        Assert.Null(response.Order);
        Assert.NotNull(response.Review);
        var group = Assert.Single(response.Review.GiftGroups);
        Assert.False(Assert.Single(group.Options, x => x.Id == offer.FirstGiftId).CanSelect);
        Assert.True(Assert.Single(group.Options, x => x.Id == offer.SecondGiftId).CanSelect);
        Assert.Empty(group.Selected);
        Assert.DoesNotContain(response.Review.Simulation.Lines, x => x.IsFreeItem);
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(draft.Header.Id)).Header.Status);
        Assert.Equal(0m, await StockAsync(offer.WarehouseId, "SP002"));
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP003"));
    }

    [Fact]
    public async Task T4_217_Cancellation_restores_only_the_selected_gift_and_its_budget()
    {
        var offer = await ConfigureGiftAsync();
        var input = await InputAsync("SP001", "THUNG", 5, 240_000);
        await SelectGiftAsync(input, offer.SecondGiftId);
        var order = await ConfirmAsync(input);
        Assert.Equal(8m, (await Budgets.GetAsync(offer.BudgetId)).Budget.Remaining);
        Assert.Equal(10m, await StockAsync(offer.WarehouseId, "SP003"));
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));

        await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);

        Assert.Equal(10m, (await Budgets.GetAsync(offer.BudgetId)).Budget.Remaining);
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP003"));
        Assert.Equal(12m, await StockAsync(offer.WarehouseId, "SP002"));
    }
}

public abstract class TcT4OrderFlowBase<TModule> : AbpDemoTestBase<TModule> where TModule : IAbpModule
{
    protected ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();
    protected IPromotionBudgetAppService Budgets => GetRequiredService<IPromotionBudgetAppService>();
    protected IRepository<T, Guid> Repo<T>() where T : class, IEntity<Guid> =>
        GetRequiredService<IRepository<T, Guid>>();

    protected async Task<SalesOrderPreviewInput> InputAsync(string productCode, string unitCode, decimal quantity, decimal price)
    {
        var lookups = await Orders.GetEditorLookupsAsync();
        var customer = Assert.Single(lookups.Customers, x => x.Code == "KH001");
        var product = Assert.Single(lookups.Products, x => x.Code == productCode);
        var unit = Assert.Single(lookups.Units[product.Id!.Value], x => x.Code == unitCode);
        var details = await Orders.GetEditorCustomerAsync(customer.Id!.Value);
        return new()
        {
            Order = new()
            {
                CustomerId = customer.Id.Value, OrderDate = new(2026, 12, 15),
                WarehouseLocationId = Assert.Single(details.Locations, x => x.Code == "KHO-NAM-A").Id,
                Lines = [new() { ProductId = product.Id.Value, UomId = unit.Id!.Value, Quantity = quantity, UnitPrice = price }]
            }
        };
    }

    protected Task<SalesOrderDetailDto> SaveAsync(SalesOrderPreviewInput input) =>
        Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = input });

    protected async Task<SalesOrderDetailDto> ConfirmAsync(SalesOrderPreviewInput input)
    {
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        var response = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));
        Assert.NotNull(response.Order);
        Assert.Equal(SalesOrderStatus.Confirmed, response.Order.Header.Status);
        return response.Order;
    }

    protected static SalesOrderWriteInput Confirmation(SalesOrderDetailDto draft, SalesOrderPreviewInput input,
        SalesOrderPreviewDto quote) =>
        new() { Preview = input, ReviewToken = quote.ReviewToken, ConcurrencyStamp = draft.ConcurrencyStamp };

    protected async Task SelectGiftAsync(SalesOrderPreviewInput input, Guid giftId)
    {
        var quote = await Orders.PreviewAsync(input);
        var group = Assert.Single(quote.GiftGroups);
        Assert.True(Assert.Single(group.Options, x => x.Id == giftId).CanSelect);
        input.GiftSelections = [new(group.BreakId, group.LineIdx, [giftId])];
    }

    protected async Task<Offer> ConfigureDiscountAsync(decimal total = 100_000, bool pendingApproval = false)
    {
        await IsolatePromotionsAsync();
        var budgetId = await BudgetAsync("T4-TIEN", BudgetUnit.Amount, total);
        return await WithUnitOfWorkAsync(async () =>
        {
            var program = NewProgram("T4-GIAM", PromotionType.D, PromoBy.A, BreakBy.A, new(2026, 12, 1));
            var tier = NewTier(program.Id, budgetId, 350_000m, 30_000m);
            await GetRequiredService<PromotionManager>().SaveAsync(program, PromotionRules.DefaultJson, [tier], [],
                new HashSet<Guid>(), true);
            program.Submit(Guid.NewGuid(), "T4", DateTime.UtcNow, pendingApproval);
            await Repo<PromotionProgram>().UpdateAsync(program);
            return new Offer(budgetId, tier.Id);
        });
    }

    protected async Task<Offer> ConfigureGiftAsync(bool chooseOne = true, decimal total = 10m, decimal firstStock = 12m,
        bool combinedDiscount = false, string paidUnit = "THUNG", decimal giftBreak = 5m,
        DateOnly? validFrom = null, bool bestDeal = false)
    {
        await IsolatePromotionsAsync();
        var budgetId = await BudgetAsync("T4-QUA", BudgetUnit.Quantity, total);
        return await WithUnitOfWorkAsync(async () =>
        {
            var warehouse = await Repo<Warehouse>().GetAsync(x => x.Code == "KHO-NAM");
            await WriteStockAsync(warehouse.Id, "SP002", firstStock);
            await WriteStockAsync(warehouse.Id, "SP003", 12m);
            var program = NewProgram("T4-QUA", combinedDiscount ? PromotionType.D : PromotionType.L,
                combinedDiscount ? PromoBy.AQ : PromoBy.Q, combinedDiscount ? BreakBy.A : BreakBy.Q,
                validFrom ?? new(2026, 12, 1));
            program.PopupToSelectFreeItem = chooseOne;
            program.AutoAddFreeItem = !chooseOne && !combinedDiscount;
            if (bestDeal)
                program.SelectionMode = SelectionMode.BestDeal;
            var tier = NewTier(program.Id, budgetId, combinedDiscount ? 350_000m : giftBreak,
                combinedDiscount ? 30_000m : 0m);
            var first = await NewGiftAsync(program.Id, tier.Id, warehouse.Id, 1, "SP002", "LOC", 1m);
            var gifts = new List<PromotionFreeItem> { first };
            if (chooseOne)
                gifts.Add(await NewGiftAsync(program.Id, tier.Id, warehouse.Id, 2, "SP003", "LON", 2m));
            var rule = new RuleNode("PREDICATE", Dimension: "PRODUCT", Operator: "IN",
                UomCode: paidUnit, Values: [new(Code: "SP001")]);
            var rules = combinedDiscount ? PromotionRules.DefaultJson :
                JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, new("ANY", [new("ALL", [rule])])),
                    PromotionRules.Json);
            await GetRequiredService<PromotionManager>().SaveAsync(program, rules, [tier], gifts, new HashSet<Guid>(), true);
            program.Complete();
            await Repo<PromotionProgram>().UpdateAsync(program);
            return new Offer(budgetId, tier.Id, warehouse.Id, first.Id, gifts.ElementAtOrDefault(1)?.Id ?? Guid.Empty);
        });
    }

    protected Task<decimal> StockAsync(Guid warehouse, string product) =>
        WithUnitOfWorkAsync(async () => (await StockRowAsync(warehouse, product)).QuantityOnHand);

    protected Task SetStockAsync(Guid warehouse, string product, decimal quantity) =>
        WithUnitOfWorkAsync(() => WriteStockAsync(warehouse, product, quantity));

    protected static (string Product, string Unit, decimal Quantity) Gift(SalesOrderLineDto line) =>
        (line.ProductCode, line.UomCode, line.Quantity);

    protected static (string OrderNo, decimal Cost) Usage(PromotionBudgetUsageDto item) => (item.OrderNo, item.Cost);

    protected static async Task AssertOrderChangedAsync(Func<Task> action) =>
        Assert.Equal(PromotionErrorCodes.OrderChanged, (await Assert.ThrowsAsync<BusinessException>(action)).Code);

    private Task IsolatePromotionsAsync() => WithUnitOfWorkAsync(async () =>
    {
        foreach (var program in await Repo<PromotionProgram>().GetListAsync(x => x.Status == PromotionStatus.Completed))
        {
            program.Cancel();
            await Repo<PromotionProgram>().UpdateAsync(program);
        }
    });

    private async Task<Guid> BudgetAsync(string code, BudgetUnit unit, decimal total)
    {
        var company = Assert.Single((await Budgets.GetTargetsAsync()).Companies, x => x.Code == "NPP1");
        var draft = await Budgets.CreateAsync(new()
        {
            Code = code, Description = "Ngân sách thử T4", AllocateTo = BudgetAllocationTarget.Company,
            ApplyFor = unit, Total = total, FromDate = new(2026, 12, 1), ToDate = new(2026, 12, 31),
            Allocations = [new() { TargetId = company.Id!.Value, Amount = total }]
        });
        return (await Budgets.CompleteAsync(draft.Budget.Id, new(draft.ConcurrencyStamp))).Budget.Id;
    }

    private static PromotionProgram NewProgram(string code, PromotionType type, PromoBy promoBy, BreakBy breakBy,
        DateOnly from) => new(Guid.NewGuid())
    {
        Code = code, Description = "Khuyến mãi thử T4", PromotionType = type, ApplyFor = type == PromotionType.D ? "C" : "P",
        PromoBy = promoBy, BreakBy = breakBy, FromDate = from, PromoEndDate = true, ToDate = new(2026, 12, 31)
    };

    private static PromotionBreak NewTier(Guid programId, Guid budgetId, decimal threshold, decimal discount) =>
        new(Guid.NewGuid())
        {
            PromotionProgramId = programId, PromotionBudgetId = budgetId, Idx = 1, Description = "Mức thử T4",
            BreakValue = threshold, Discount = discount
        };

    private async Task<PromotionFreeItem> NewGiftAsync(Guid programId, Guid tierId, Guid warehouseId, int index,
        string productCode, string unitCode, decimal quantity)
    {
        var product = await Repo<Product>().GetAsync(x => x.Code == productCode);
        var unit = await Repo<UnitOfMeasure>().GetAsync(x => x.Code == unitCode);
        return new(Guid.NewGuid())
        {
            PromotionProgramId = programId, PromotionBreakId = tierId, Idx = index,
            ProductId = product.Id, UomId = unit.Id, Quantity = quantity, WarehouseId = warehouseId
        };
    }

    private async Task<ProductWarehouse> StockRowAsync(Guid warehouse, string productCode)
    {
        var product = await Repo<Product>().GetAsync(x => x.Code == productCode);
        return await Repo<ProductWarehouse>().GetAsync(x => x.WarehouseId == warehouse && x.ProductId == product.Id);
    }

    private async Task WriteStockAsync(Guid warehouse, string productCode, decimal quantity)
    {
        var stock = await StockRowAsync(warehouse, productCode);
        stock.QuantityOnHand = quantity;
        await Repo<ProductWarehouse>().UpdateAsync(stock);
    }

    protected sealed record Offer(Guid BudgetId, Guid BreakId, Guid WarehouseId = default,
        Guid FirstGiftId = default, Guid SecondGiftId = default);
}
