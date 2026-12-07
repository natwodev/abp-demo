using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class PromotionApplicationTests
{
    [Fact]
    public async Task Sales_order_confirmations_charge_only_the_chosen_gift_and_reverse_exactly_once()
    {
        var input = await SalesOrderInputAsync(10);
        var alternative = Guid.NewGuid();
        await WithUnitOfWorkAsync(async () =>
        {
            var programs = GetRequiredService<IRepository<PromotionProgram, Guid>>();
            var program = await programs.GetAsync(x => x.Code == "TET27-THUNG");
            program.PopupToSelectFreeItem = true;
            await programs.UpdateAsync(program);
            var budget = await GetRequiredService<IRepository<PromotionBudget, Guid>>().GetAsync(x => x.Code == "NS-QUA");
            var tiers = GetRequiredService<IRepository<PromotionBreak, Guid>>();
            var tier = await tiers.GetAsync(x => x.PromotionProgramId == program.Id && x.BreakValue == 10);
            tier.PromotionBudgetId = budget.Id;
            await tiers.UpdateAsync(tier);
            var units = await lookups.GetUnitsAsync(input.Order.Lines[0].ProductId);
            await GetRequiredService<IRepository<PromotionFreeItem, Guid>>().InsertAsync(new(alternative)
            {
                PromotionProgramId = program.Id, PromotionBreakId = tier.Id, ProductId = input.Order.Lines[0].ProductId,
                UomId = Assert.Single(units, x => x.Code == "CHAI").Id!.Value, Quantity = 2, Idx = 2
            });
        });

        var id = Guid.NewGuid();
        var initial = await ResourcesAsync("NS-QUA", "KHO-BAC");
        var pending = await orders.PreviewAsync(input);
        Assert.True(pending.NeedsGiftSelection);
        var group = Assert.Single(pending.GiftGroups);
        Assert.True(group.ChooseOne);
        Assert.Equal(2, group.Options.Count);
        Assert.DoesNotContain(pending.Simulation.Lines, x => x.IsFreeItem);

        var blocked = await orders.ConfirmOrderAsync(id, new() { Preview = input, ReviewToken = pending.ReviewToken });
        Assert.Null(blocked.Order);
        Assert.True(blocked.Review!.NeedsGiftSelection);
        Assert.Equal(0, (await orders.GetListAsync(new())).TotalCount);

        input.GiftSelections = [new(group.BreakId, group.LineIdx, [Guid.NewGuid()])];
        var forged = await orders.ConfirmOrderAsync(id, new() { Preview = input, ReviewToken = pending.ReviewToken });
        Assert.Null(forged.Order);
        Assert.True(forged.Review!.NeedsGiftSelection);

        input.GiftSelections = [new(group.BreakId, group.LineIdx, [alternative])];
        var preview = await orders.PreviewAsync(input);
        Assert.False(preview.NeedsGiftSelection);
        Assert.Equal(2, Assert.Single(preview.Simulation.Lines, x => x.IsFreeItem).Quantity);
        var saved = await orders.SaveDraftAsync(id, new() { Preview = input });
        Assert.Equal(SalesOrderStatus.Draft, saved.Header.Status);
        Assert.Equal(alternative, Assert.Single(Assert.Single((await orders.GetAsync(id)).GiftSelections).ItemIds));
        Assert.Empty(saved.Logs);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));

        input.Order.Note = "Updated draft";
        var update = await orders.SaveDraftAsync(id, new() { Preview = input, ConcurrencyStamp = saved.ConcurrencyStamp });
        Assert.NotEqual(saved.ConcurrencyStamp, update.ConcurrencyStamp);
        Assert.Single(update.Lines);
        Assert.Equal(1, (await orders.GetListAsync(new()
        {
            Status = SalesOrderStatus.Draft, Search = "KH007", FromDate = input.Order.OrderDate, ToDate = input.Order.OrderDate
        })).TotalCount);
        Assert.Empty((await orders.GetListAsync(new() { FromDate = input.Order.OrderDate.AddDays(1) })).Items);
        var stale = await Assert.ThrowsAsync<BusinessException>(() =>
            orders.SaveDraftAsync(id, new() { Preview = input, ConcurrencyStamp = saved.ConcurrencyStamp }));
        Assert.Equal(PromotionErrorCodes.OrderChanged, stale.Code);

        var confirmation = new SalesOrderWriteInput
        {
            Preview = input, ConcurrencyStamp = update.ConcurrencyStamp, ReviewToken = preview.ReviewToken
        };
        var attempts = await Task.WhenAll(Task.Run(AttemptConfirmationAsync), Task.Run(AttemptConfirmationAsync));
        Assert.Contains(attempts, x => x?.Header.Status == SalesOrderStatus.Confirmed);
        var confirmed = await orders.GetAsync(id);
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Header.Status);
        Assert.Equal(2, Assert.Single(confirmed.Lines, x => x.IsFreeItem).Quantity);
        Assert.Equal(2, Assert.Single(confirmed.Discounts).BudgetCost);
        var after = (initial.Stock - 2, initial.Budget - 2, initial.Allocation + 2);
        Assert.Equal(after, await ResourcesAsync("NS-QUA", "KHO-BAC"));

        var retry = (await orders.ConfirmOrderAsync(id, confirmation)).Order!;
        Assert.Equal(confirmed.Header.OrderNo, retry.Header.OrderNo);
        Assert.Single(retry.Logs);
        Assert.Equal(after, await ResourcesAsync("NS-QUA", "KHO-BAC"));

        var copyId = Guid.NewGuid();
        var copy = await orders.DuplicateAsync(id, copyId);
        Assert.Equal(SalesOrderStatus.Draft, copy.Header.Status);
        Assert.False(Assert.Single(copy.Lines).IsFreeItem);
        Assert.Empty(copy.GiftSelections);
        Assert.Equal(copyId, (await orders.DuplicateAsync(id, copyId)).Header.Id);
        await orders.DeleteDraftAsync(copyId, copy.ConcurrencyStamp!);
        Assert.Single((await orders.GetListAsync(new())).Items);

        Assert.Equal(SalesOrderStatus.Cancelled, (await orders.CancelAsync(id, confirmed.ConcurrencyStamp)).Header.Status);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));
        await orders.CancelAsync(id, confirmed.ConcurrencyStamp);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));

        async Task<SalesOrderDetailDto?> AttemptConfirmationAsync()
        {
            using var scope = ServiceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ISalesOrderAppService>();
            try
            {
                return (await service.ConfirmOrderAsync(id, confirmation)).Order;
            }
            catch (AbpDbConcurrencyException)
            {
                return null;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 5 or 6 })
            {
                return null;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
            {
                return null;
            }
        }
    }

    [Fact]
    public async Task A_changed_promotion_requires_review_and_keeps_the_draft_until_the_new_quote_is_confirmed()
    {
        var input = await SalesOrderInputAsync(5);
        var id = Guid.NewGuid();
        var oldPreview = await orders.PreviewAsync(input);
        Assert.Single(oldPreview.Simulation.Lines, x => x.IsFreeItem);
        var draft = await orders.SaveDraftAsync(id, new() { Preview = input });
        var initial = await ResourcesAsync("NS-QUA", "KHO-BAC");
        await WithUnitOfWorkAsync(async () =>
        {
            var programs = GetRequiredService<IRepository<PromotionProgram, Guid>>();
            var program = await programs.GetAsync(x => x.Code == "TET27-THUNG");
            program.Cancel();
            await programs.UpdateAsync(program);
        });

        var confirmation = new SalesOrderWriteInput
        {
            Preview = input, ConcurrencyStamp = draft.ConcurrencyStamp, ReviewToken = oldPreview.ReviewToken
        };
        var changed = await orders.ConfirmOrderAsync(id, confirmation);
        Assert.Null(changed.Order);
        Assert.NotEqual(oldPreview.ReviewToken, changed.Review!.ReviewToken);
        Assert.DoesNotContain(changed.Review.Simulation.Lines, x => x.IsFreeItem);
        Assert.Equal(SalesOrderStatus.Draft, (await orders.GetAsync(id)).Header.Status);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));

        confirmation.ReviewToken = changed.Review.ReviewToken;
        var confirmed = (await orders.ConfirmOrderAsync(id, confirmation)).Order!;
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Header.Status);
        Assert.Equal(PromotionChangeType.NoOp, Assert.Single(confirmed.Logs).ChangeType);
        Assert.Equal(initial, await ResourcesAsync("NS-QUA", "KHO-BAC"));
    }

    private async Task<SalesOrderPreviewInput> SalesOrderInputAsync(decimal quantity)
    {
        var choices = await orders.GetEditorLookupsAsync();
        var customer = Assert.Single(choices.Customers, x => x.Code == "KH007");
        var product = Assert.Single(choices.Products, x => x.Code == "SP001");
        var unit = Assert.Single(choices.Units[product.Id!.Value], x => x.Code == "THUNG");
        var profile = await orders.GetEditorCustomerAsync(customer.Id!.Value);
        Assert.NotEmpty(profile.Company);
        Assert.True(profile.Stock[product.Id.Value] > 0);
        return new()
        {
            Order = new()
            {
                CustomerId = customer.Id.Value, OrderDate = new(2026, 12, 7), PromotionChannelId = choices.Channels[0].Id,
                Lines = [new() { ProductId = product.Id.Value, UomId = unit.Id!.Value, Quantity = quantity }]
            }
        };
    }
}
