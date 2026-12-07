using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public class TcT4SalesCoverage : AbpDemoEntityFrameworkCoreTestBase
{
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();
    private static readonly DateOnly OrderDate = new(2026, 12, 15);

    [Theory]
    [InlineData("T4-067", 15, null)]
    [InlineData("T4-068", 14, BudgetRejectionCause.NotStarted)]
    [InlineData("T4-069", 20, null)]
    [InlineData("T4-070", 21, BudgetRejectionCause.Expired)]
    [InlineData("T4-071", 15, BudgetRejectionCause.Open)]
    [InlineData("T4-072", 15, null)]
    [InlineData("T4-073", 15, BudgetRejectionCause.Insufficient)]
    [InlineData("T4-076", 15, BudgetRejectionCause.MissingAllocation)]
    [InlineData("T4-077", 15, BudgetRejectionCause.MissingAllocation)]
    [InlineData("T4-078", 15, BudgetRejectionCause.MissingAllocation)]
    public async Task Amount_budget_gate(string tc, int day, BudgetRejectionCause? rejection)
    {
        var total = tc switch { "T4-072" => 30_000m, "T4-073" => 29_999m, _ => 100_000m };
        var salesperson = tc is "T4-077" or "T4-078";
        var target = tc switch { "T4-076" => "NPP2", "T4-077" => "NV02", "T4-078" => "NV01", _ => "NPP1" };
        var budget = await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            if (tc == "T4-078")
            {
                var customer = await Repo<Customer>().GetAsync(x => x.Code == "KH001");
                customer.SalesPersonId = null;
                await Repo<Customer>().UpdateAsync(customer);
            }
            var funds = await AddBudgetAsync(BudgetUnit.Amount, total,
                salesperson ? BudgetAllocationTarget.Salesperson : BudgetAllocationTarget.Company,
                tc == "T4-073" ? [] : [target], tc == "T4-071" ? BudgetStatus.Open : BudgetStatus.Completed);
            await AddAmountOfferAsync("T4-GIAM", funds);
            return funds;
        });
        var input = await InputAsync();
        input.Order.OrderDate = new(2026, 12, day);
        var preview = await Orders.PreviewAsync(input);
        if (rejection.HasValue)
        {
            Assert.Equal(0m, preview.Simulation.DiscountTotal);
            Assert.DoesNotContain(preview.Simulation.Applied, x => x.Code == "T4-GIAM");
            var denied = Assert.Single(preview.Simulation.Rejected, x => x.Code == "T4-GIAM");
            Assert.Equal(PromotionReason.BudgetExhausted, denied.Reason);
            var trace = Assert.IsType<PromotionBudgetRejection>(denied.Trace?.Budget);
            Assert.Equal((budget.Id, rejection.Value, 30_000m), (trace.BudgetId, trace.Cause, trace.Required));
            if (tc == "T4-073")
                Assert.Equal(29_999m, trace.Available);
            return;
        }

        Assert.Equal(30_000m, preview.Simulation.DiscountTotal);
        var confirmed = await ConfirmAsync(input, preview);
        var discount = Assert.Single(confirmed.Discounts);
        Assert.Equal(budget.Id, discount.PromotionBudgetId);
        Assert.Equal(30_000m, discount.BudgetCost);
    }

    [Theory]
    [InlineData("T4-075")]
    [InlineData("T4-080")]
    [InlineData("T4-081")]
    [InlineData("T4-084")]
    public async Task Amount_award_charges_common_or_targeted_funds(string tc)
    {
        var budget = await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            var funds = await AddBudgetAsync(tc == "T4-084" ? BudgetUnit.Portion : BudgetUnit.Amount,
                tc == "T4-084" ? 5 : 100_000,
                tc == "T4-081" ? BudgetAllocationTarget.Salesperson : BudgetAllocationTarget.Company,
                tc switch { "T4-075" => [], "T4-081" => ["NV01", "NV02"], _ => ["NPP1"] });
            await AddAmountOfferAsync("T4-GIAM", funds);
            return funds;
        });
        var input = tc == "T4-084" ? await InputAsync(quantity: 4, price: 100_000) : await InputAsync();
        var preview = await Orders.PreviewAsync(input);
        Assert.Equal(30_000m, preview.Simulation.DiscountTotal);
        var confirmed = await ConfirmAsync(input, preview);
        var discount = Assert.Single(confirmed.Discounts);
        Assert.Equal(budget.Id, discount.PromotionBudgetId);

        var saved = await GetRequiredService<IPromotionBudgetAppService>().GetAsync(budget.Id);
        var cost = tc == "T4-084" ? 1m : 30_000m;
        Assert.Equal(cost, discount.BudgetCost);
        Assert.Equal(cost, saved.Budget.Used);
        Assert.Equal(tc == "T4-084" ? 4m : 70_000m, saved.Budget.Remaining);
        if (tc == "T4-075")
        {
            Assert.Empty(saved.Allocations);
            using var ledger = JsonDocument.Parse(Assert.Single(confirmed.Logs).RawJson);
            var movement = Assert.Single(ledger.RootElement.GetProperty("movements").GetProperty("charges").EnumerateArray());
            Assert.False(movement.TryGetProperty("allocationId", out var allocation)
                && allocation.ValueKind != JsonValueKind.Null);
        }
        if (tc == "T4-081")
        {
            Assert.Equal(30_000m, Assert.Single(saved.Allocations, x => x.Code == "NV01").Used);
            Assert.Equal(0m, Assert.Single(saved.Allocations, x => x.Code == "NV02").Used);
        }
    }

    [Theory]
    [InlineData("T4-082", BudgetUnit.Quantity, "LOC", 2, 4, 4)]
    [InlineData("T4-083", BudgetUnit.Portion, "LON", 3, 2, 6)]
    public async Task Gift_budget_uses_gift_units_or_award_occurrences(string tc, BudgetUnit unit, string giftUnit,
        int perAward, int expectedCost, int expectedGifts)
    {
        var fixture = await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            var funds = await AddBudgetAsync(unit, 10, BudgetAllocationTarget.Company, ["NPP1"]);
            var stock = await SetStockAsync("SP002", 12);
            await AddGiftOfferAsync("T4-QUA", 5, "SP002", giftUnit, perAward, funds);
            return (funds.Id, StockId: stock.Id);
        });
        var input = await InputAsync("SP001", "THUNG", 10, 240_000);
        var preview = await Orders.PreviewAsync(input);
        if (tc == "T4-082")
        {
            Assert.DoesNotContain(preview.Simulation.Lines, x => x.IsFreeItem);
            Assert.Equal(PromotionReason.OutOfStock, Assert.Single(preview.Simulation.Rejected, x => x.Code == "T4-QUA").Reason);

            // Bổ sung tồn vừa đủ để kiểm chi phí của 4 lốc theo SPEC.md §4.7–8.
            await WithUnitOfWorkAsync(() => SetStockAsync("SP002", 24));
            preview = await Orders.PreviewAsync(input);
        }
        var award = Assert.Single(Assert.Single(preview.Simulation.Applied, x => x.Code == "T4-QUA").Awards);
        Assert.Equal(2m, award.Times);
        var confirmed = await ConfirmAsync(input, preview);
        Assert.Equal(expectedGifts, Assert.Single(confirmed.Lines, x => x.IsFreeItem).Quantity);
        Assert.Equal(expectedCost, Assert.Single(confirmed.Discounts).BudgetCost);
        var budget = await GetRequiredService<IPromotionBudgetAppService>().GetAsync(fixture.Id);
        Assert.Equal(expectedCost, budget.Budget.Used);
        var remainingStock = await WithUnitOfWorkAsync(async () => (await Repo<ProductWarehouse>().GetAsync(fixture.StockId)).QuantityOnHand);
        Assert.Equal(tc == "T4-082" ? 0m : 6m, remainingStock);
    }

    [Fact]
    public async Task T4_085_Incompatible_legacy_budget_rejects_gift()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            var funds = await AddBudgetAsync(BudgetUnit.Amount, 100_000, BudgetAllocationTarget.Company, ["NPP1"]);
            await AddGiftOfferAsync("T4-SAI-UNIT", 5, "SP002", "LON", 3, funds);
        });
        var result = (await Orders.PreviewAsync(await InputAsync("SP001", "THUNG", 5, 240_000))).Simulation;
        Assert.DoesNotContain(result.Applied, x => x.Code == "T4-SAI-UNIT");
        Assert.DoesNotContain(result.Lines, x => x.IsFreeItem);
        var rejection = Assert.Single(result.Rejected, x => x.Code == "T4-SAI-UNIT");
        Assert.Equal(PromotionReason.BudgetExhausted, rejection.Reason);
        Assert.Equal(BudgetRejectionCause.WrongUnit, rejection.Trace?.Budget?.Cause);
    }

    [Fact]
    public async Task T4_086_Later_program_sees_budget_left_by_first()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            var funds = await AddBudgetAsync(BudgetUnit.Amount, 50_000, BudgetAllocationTarget.Company, []);
            await AddAmountOfferAsync("T4-A", funds, priority: 1);
            await AddAmountOfferAsync("T4-B", funds, discount: 25_000, priority: 2);
        });
        var result = (await Orders.PreviewAsync(await InputAsync())).Simulation;
        Assert.Equal(30_000m, result.DiscountTotal);
        Assert.Equal("T4-A", Assert.Single(result.Applied).Code);
        var second = Assert.Single(result.Rejected, x => x.Code == "T4-B");
        Assert.Equal(PromotionReason.BudgetExhausted, second.Reason);
        var trace = Assert.IsType<PromotionBudgetRejection>(second.Trace?.Budget);
        Assert.Equal((BudgetRejectionCause.Insufficient, 20_000m, 25_000m), (trace.Cause, trace.Available, trace.Required));
    }

    [Fact]
    public async Task T4_122_Date_filter_includes_both_endpoints()
    {
        var input = await InputAsync();
        var dates = new[] { 14, 15, 20, 21 }.Select(day => new DateOnly(2026, 12, day)).ToArray();
        foreach (var date in dates)
        {
            input.Order.OrderDate = date;
            await Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = input });
        }

        var filtered = await Orders.GetListAsync(new() { FromDate = dates[1], ToDate = dates[2] });
        Assert.Equal(2L, filtered.TotalCount);
        Assert.Equal(dates[1..3], filtered.Items.Select(x => x.OrderDate).Order().ToArray());
    }

    [Theory]
    [InlineData("T4-128", PromotionErrorCodes.OrderFields)]
    [InlineData("T4-129", PromotionErrorCodes.OrderLocation)]
    [InlineData("T4-135", PromotionErrorCodes.OrderLineInvalid)]
    [InlineData("T4-136", PromotionErrorCodes.OrderLineInvalid)]
    [InlineData("T4-138", PromotionErrorCodes.OrderLineInvalid)]
    [InlineData("T4-140", PromotionErrorCodes.OrderLineInvalid)]
    [InlineData("T4-141", PromotionErrorCodes.OrderFields)]
    public async Task Invalid_draft_is_rejected_without_persisting(string tc, string expectedCode)
    {
        var input = tc == "T4-128" ? await InputAsync() : await InputAsync("SP001", "CHAI", 1, 10_000);
        var line = Assert.Single(input.Order.Lines);
        switch (tc)
        {
            case "T4-128":
                input.Order.CustomerId = Guid.Empty;
                break;
            case "T4-129":
                input.Order.WarehouseLocationId = await WithUnitOfWorkAsync(async () =>
                    (await Repo<WarehouseLocation>().GetAsync(x => x.Code == "KHO-BAC-A")).Id);
                break;
            case "T4-135":
                line.Quantity = 0;
                break;
            case "T4-136":
                line.Quantity = -1;
                break;
            case "T4-138":
                line.UnitPrice = -1;
                break;
            case "T4-140":
                line.UomId = await UnitAsync("KG");
                break;
            case "T4-141":
                input.Order.Note = new string('A', 2001);
                break;
        }
        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = input }));
        Assert.Equal(expectedCode, error.Code);
        Assert.Empty((await Orders.GetListAsync(new())).Items);
    }

    [Theory]
    [InlineData("T4-137", 0.0001, 10000, 1)]
    [InlineData("T4-139", 1, 0, 0)]
    public async Task Valid_quantity_and_price_boundaries_persist(string tc, double quantity, int price, int amount)
    {
        var input = await InputAsync("SP001", "CHAI", (decimal)quantity, price);
        var id = Guid.NewGuid();
        await Orders.SaveDraftAsync(id, new() { Preview = input });
        var saved = await Orders.GetAsync(id);
        var line = Assert.Single(saved.Lines);
        Assert.True(line.Quantity == (decimal)quantity, $"{tc}: quantity {line.Quantity}, expected {quantity}");
        Assert.Equal((decimal)price, line.UnitPrice);
        Assert.Equal((decimal)amount, line.Amount);
        Assert.Equal(amount, saved.Header.SubTotal);
    }

    [Fact]
    public async Task T4_142_Repeated_product_keeps_each_line_and_its_price()
    {
        var input = await InputAsync("SP001", "CHAI", 1, 10_000);
        var first = Assert.Single(input.Order.Lines);
        input.Order.Lines.Add(new()
        {
            ProductId = first.ProductId, UomId = first.UomId, Quantity = 2, UnitPrice = 11_000
        });
        var id = Guid.NewGuid();
        await Orders.SaveDraftAsync(id, new() { Preview = input });
        var saved = await Orders.GetAsync(id);
        Assert.Equal(32_000m, saved.Header.SubTotal);
        Assert.Collection(saved.Lines, x => Assert.Equal(10_000m, x.Amount), x => Assert.Equal(22_000m, x.Amount));
    }

    [Theory]
    [InlineData("T4-180", 7, ThresholdType.Percent, 70, null, null, true, 3)]
    [InlineData("T4-181", 6.9, ThresholdType.Percent, 70, null, null, true, null)]
    [InlineData("T4-182", 7, ThresholdType.Quantity, 3, null, null, true, 3)]
    [InlineData("T4-183", 6, ThresholdType.Quantity, 3, null, null, true, null)]
    [InlineData("T4-186", 7, ThresholdType.Percent, 90, ThresholdType.Quantity, 3, true, 3)]
    [InlineData("T4-187", 7, ThresholdType.Percent, 80, null, null, true, null)]
    [InlineData("T4-188", 9, null, null, ThresholdType.Never, null, true, null)]
    [InlineData("T4-189", 9, ThresholdType.Never, null, null, null, true, null)]
    [InlineData("T4-190", 1, null, null, null, null, true, 9)]
    [InlineData("T4-191", 7, null, null, ThresholdType.Quantity, 3, false, null)]
    public async Task Gift_suggestion_threshold(string tc, double quantity, ThresholdType? programThreshold,
        int? programValue, ThresholdType? tierThreshold, int? tierValue, bool allow, int? expectedAddition)
    {
        var program = await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            return await AddGiftOfferAsync("T4-GY", 10, "SP001", "THUNG", 1,
                allowSuggestions: allow, programThreshold: programThreshold, programValue: programValue,
                tierThreshold: tierThreshold, tierValue: tierValue);
        });
        var input = await InputAsync("SP001", "THUNG", (decimal)quantity, 240_000);
        var preview = await Orders.PreviewAsync(input);
        var suggestions = preview.Suggestions.Where(x => x.ProgramId == program.Id).ToArray();
        Assert.True(suggestions.Length == (expectedAddition.HasValue ? 1 : 0),
            $"{tc}: received {suggestions.Length} suggestion(s)");
        if (!expectedAddition.HasValue)
            return;

        var suggestion = suggestions[0];
        Assert.Equal(input.Order.Lines[0].ProductId, suggestion.ProductId);
        Assert.Equal(input.Order.Lines[0].UomId, suggestion.UomId);
        Assert.Equal((decimal)expectedAddition.Value, suggestion.Quantity);
        Assert.Equal(1m, Assert.Single(suggestion.Gifts).Quantity);
    }

    [Theory]
    [InlineData("T4-184", 3, 100000, true)]
    [InlineData("T4-185", 1, 299999, false)]
    public async Task Amount_suggestion_threshold(string tc, int quantity, int unitPrice, bool expected)
    {
        var program = await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            return await AddAmountOfferAsync("T4-GY", null, 400_000, 10, promoBy: PromoBy.P,
                suggestionThreshold: ThresholdType.Amount, suggestionValue: 100_000);
        });
        var input = await InputAsync(quantity: quantity, price: unitPrice);
        var preview = await Orders.PreviewAsync(input);
        var suggestions = preview.Suggestions.Where(x => x.ProgramId == program.Id).ToArray();
        Assert.True(suggestions.Length == (expected ? 1 : 0), $"{tc}: received {suggestions.Length} suggestion(s)");
        if (!expected)
            return;

        var suggestion = suggestions[0];
        Assert.Equal(input.Order.Lines[0].ProductId, suggestion.ProductId);
        Assert.Equal(input.Order.Lines[0].UomId, suggestion.UomId);
        Assert.Equal(1m, suggestion.Quantity);
        input.Order.Lines[0].Quantity += suggestion.Quantity;
        var amended = (await Orders.PreviewAsync(input)).Simulation;
        Assert.Equal(400_000m, amended.SubTotal);
        Assert.Equal(40_000m, amended.DiscountTotal);
    }

    [Theory]
    [InlineData("T4-195", PromotionReason.BudgetExhausted)]
    [InlineData("T4-196", PromotionReason.OutOfStock)]
    [InlineData("T4-197", PromotionReason.RuleNotMatched)]
    [InlineData("T4-198", PromotionReason.Excluded)]
    public async Task Suggestions_require_the_amended_order_to_win(string tc, PromotionReason reason)
    {
        var program = await WithUnitOfWorkAsync(async () =>
        {
            await DisableSampleOffersAsync();
            PromotionBudget? funds = null;
            if (tc == "T4-195")
                funds = await AddBudgetAsync(BudgetUnit.Quantity, 1, BudgetAllocationTarget.Company, ["NPP1"], used: 1);
            if (tc == "T4-196")
                await SetStockAsync("SP001", 23);
            var offer = await AddGiftOfferAsync("T4-GY", 10, "SP001", "THUNG", 1, funds, allowSuggestions: true,
                goldOnly: tc == "T4-197");
            if (tc == "T4-198")
            {
                await GetRequiredService<IUnitOfWorkManager>().Current!.SaveChangesAsync();
                await AddGiftOfferAsync("T4-CHAN", 5, "SP001", "THUNG", 1, priority: 1, excludes: offer.Id);
            }
            return offer;
        });
        var input = await InputAsync("SP001", "THUNG", 9, 240_000, tc == "T4-197" ? "KH002" : "KH001");
        var preview = await Orders.PreviewAsync(input);
        Assert.DoesNotContain(preview.Suggestions, x => x.ProgramId == program.Id);
        if (tc == "T4-198")
            Assert.Contains(preview.Simulation.Applied, x => x.Code == "T4-CHAN");

        input.Order.Lines[0].Quantity = 10;
        var amended = (await Orders.PreviewAsync(input)).Simulation;
        Assert.DoesNotContain(amended.Applied, x => x.ProgramId == program.Id);
        Assert.Equal(reason, Assert.Single(amended.Rejected, x => x.ProgramId == program.Id).Reason);
        if (tc == "T4-198")
            Assert.Contains(amended.Applied, x => x.Code == "T4-CHAN");
    }

    private IRepository<TEntity, Guid> Repo<TEntity>() where TEntity : class, IEntity<Guid> =>
        GetRequiredService<IRepository<TEntity, Guid>>();

    private async Task<SalesOrderPreviewInput> InputAsync(string productCode = "SP015", string unitCode = "HOP",
        decimal quantity = 1m, decimal price = 400_000m, string customerCode = "KH001")
    {
        var lookups = await Orders.GetEditorLookupsAsync();
        var customer = Assert.Single(lookups.Customers, x => x.Code == customerCode);
        var product = Assert.Single(lookups.Products, x => x.Code == productCode);
        var unit = Assert.Single(lookups.Units[product.Id!.Value], x => x.Code == unitCode);
        return new()
        {
            Order = new()
            {
                CustomerId = customer.Id!.Value, OrderDate = OrderDate,
                Lines = [new() { ProductId = product.Id.Value, UomId = unit.Id!.Value, Quantity = quantity, UnitPrice = price }]
            }
        };
    }

    private async Task<SalesOrderDetailDto> ConfirmAsync(SalesOrderPreviewInput input, SalesOrderPreviewDto preview)
    {
        var confirmed = await Orders.ConfirmOrderAsync(Guid.NewGuid(), new() { Preview = input, ReviewToken = preview.ReviewToken });
        Assert.Null(confirmed.Review);
        return Assert.IsType<SalesOrderDetailDto>(confirmed.Order);
    }

    private async Task DisableSampleOffersAsync()
    {
        foreach (var active in await Repo<PromotionProgram>().GetListAsync(x => x.Status == PromotionStatus.Completed))
        {
            active.Cancel();
            await Repo<PromotionProgram>().UpdateAsync(active);
        }
    }

    private async Task<PromotionBudget> AddBudgetAsync(BudgetUnit unit, decimal total, BudgetAllocationTarget allocation,
        string[] targets, BudgetStatus status = BudgetStatus.Completed, decimal used = 0m)
    {
        var budget = new PromotionBudget(Guid.NewGuid())
        {
            Code = "T4-TIEN", Description = "Ngân sách thử T4", ApplyFor = unit, AllocateTo = allocation,
            FromDate = OrderDate, ToDate = new(2026, 12, 20), Status = status, TotalBudget = total,
            AllocatedBudget = targets.Length == 0 ? 0m : total, UsedBudget = used, RemainingBudget = total - used
        };
        await Repo<PromotionBudget>().InsertAsync(budget);
        foreach (var target in targets)
        {
            await Repo<PromotionBudgetAllocation>().InsertAsync(new(Guid.NewGuid())
            {
                PromotionBudgetId = budget.Id, AllocatedAmount = total / targets.Length, UsedAmount = used,
                CompanyId = allocation == BudgetAllocationTarget.Company ? (await Repo<Company>().GetAsync(x => x.Code == target)).Id : null,
                SalesPersonId = allocation == BudgetAllocationTarget.Salesperson ? (await Repo<SalesPerson>().GetAsync(x => x.Code == target)).Id : null
            });
        }
        return budget;
    }

    private async Task<PromotionProgram> AddAmountOfferAsync(string code, PromotionBudget? funds,
        decimal threshold = 350_000m, decimal discount = 30_000m, int priority = 100, PromoBy promoBy = PromoBy.A,
        ThresholdType? suggestionThreshold = null, decimal? suggestionValue = null)
    {
        var program = NewProgram(code, PromotionType.D, promoBy, BreakBy.A, priority);
        program.AllowInSuggestions = suggestionThreshold.HasValue;
        program.SuggestionThresholdType = suggestionThreshold;
        program.SuggestionThresholdValue = suggestionValue;
        return await SaveOfferAsync(program, new(Guid.NewGuid())
        {
            PromotionProgramId = program.Id, Idx = 1, Description = "Mức giảm tiền",
            BreakValue = threshold, Discount = discount
        }, [], PromotionRules.DefaultJson, funds, null);
    }

    private async Task<PromotionProgram> AddGiftOfferAsync(string code, int threshold, string giftProduct, string giftUnit,
        decimal giftQuantity, PromotionBudget? funds = null, bool allowSuggestions = false, int priority = 100,
        ThresholdType? programThreshold = null, decimal? programValue = null, ThresholdType? tierThreshold = null,
        decimal? tierValue = null, bool goldOnly = false, Guid? excludes = null)
    {
        var program = NewProgram(code, PromotionType.L, PromoBy.Q, BreakBy.Q, priority);
        program.AutoAddFreeItem = true;
        program.AllowInSuggestions = allowSuggestions;
        program.SuggestionThresholdType = programThreshold;
        program.SuggestionThresholdValue = programValue;
        var tier = new PromotionBreak(Guid.NewGuid())
        {
            PromotionProgramId = program.Id, Idx = 1, Description = "Mức hàng tặng", BreakValue = threshold,
            SuggestedThresholdType = tierThreshold, SuggestedThresholdValue = tierValue
        };
        var product = await Repo<Product>().GetAsync(x => x.Code == giftProduct);
        var warehouse = await Repo<Warehouse>().GetAsync(x => x.Code == "KHO-NAM");
        var gift = new PromotionFreeItem(Guid.NewGuid())
        {
            PromotionProgramId = program.Id, PromotionBreakId = tier.Id, Idx = 1,
            ProductId = product.Id, UomId = await UnitAsync(giftUnit), Quantity = giftQuantity, WarehouseId = warehouse.Id
        };
        var conditions = new System.Collections.Generic.List<RuleNode?>
        {
            new("PREDICATE", Dimension: "PRODUCT", Operator: "IN", UomCode: "THUNG", Values: [new(Code: "SP001")])
        };
        if (goldOnly)
            conditions.Add(new("PREDICATE", Dimension: "CUSTOMER_PRICE_CLASS", Operator: "IN", Values: [new(Code: "GOLD")]));
        var rules = JsonSerializer.Serialize(new RuleTree(PromotionRules.Version,
            new("ANY", Children: [new("ALL", Children: conditions)])), PromotionRules.Json);
        return await SaveOfferAsync(program, tier, [gift], rules, funds, excludes);
    }

    private static PromotionProgram NewProgram(string code, PromotionType type, PromoBy reward, BreakBy basis, int priority) =>
        new(Guid.NewGuid())
        {
            Code = code, Description = code, PromotionType = type, PromoBy = reward, BreakBy = basis,
            ApplyFor = type == PromotionType.D ? "C" : "P",
            PromoEndDate = true, FromDate = new(2026, 12, 1), ToDate = new(2026, 12, 31), PromoPriorityOrder = priority
        };

    private async Task<PromotionProgram> SaveOfferAsync(PromotionProgram program, PromotionBreak tier,
        PromotionFreeItem[] gifts, string rules, PromotionBudget? funds, Guid? excludes)
    {
        await GetRequiredService<PromotionManager>().SaveAsync(program, rules, [tier], gifts,
            excludes.HasValue ? new System.Collections.Generic.HashSet<Guid> { excludes.Value } : new(), isNew: true);
        // Persist the link as an existing configuration, including fixtures that are intentionally no longer valid.
        tier.PromotionBudgetId = funds?.Id;
        program.Complete();
        return program;
    }

    private Task<Guid> UnitAsync(string code) =>
        WithUnitOfWorkAsync(async () => (await Repo<UnitOfMeasure>().GetAsync(x => x.Code == code)).Id);

    private async Task<ProductWarehouse> SetStockAsync(string productCode, int quantity)
    {
        var product = await Repo<Product>().GetAsync(x => x.Code == productCode);
        var warehouse = await Repo<Warehouse>().GetAsync(x => x.Code == "KHO-NAM");
        var stock = await Repo<ProductWarehouse>().GetAsync(x => x.ProductId == product.Id && x.WarehouseId == warehouse.Id);
        stock.QuantityOnHand = quantity;
        await Repo<ProductWarehouse>().UpdateAsync(stock);
        return stock;
    }
}

