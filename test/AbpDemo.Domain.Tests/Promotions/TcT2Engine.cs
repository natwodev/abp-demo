using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class TcT2Engine
{
    private static readonly DateOnly OrderDate = new(2026, 12, 7);
    private static readonly DateOnly ProgramStart = new(2026, 12, 1);
    private static readonly DateOnly ProgramEnd = new(2027, 1, 31);
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid OtherCompany = Guid.NewGuid();
    private static readonly Guid SalesPerson = Guid.NewGuid();
    private static readonly Guid OtherSalesPerson = Guid.NewGuid();
    private static readonly Guid Warehouse = Guid.NewGuid();
    private static readonly Guid OtherWarehouse = Guid.NewGuid();
    private static readonly Guid Bottle = Guid.NewGuid();
    private static readonly Guid Carton = Guid.NewGuid();
    private static readonly Guid Packet = Guid.NewGuid();
    private static readonly Guid Box = Guid.NewGuid();
    private static readonly Guid Kilogram = Guid.NewGuid();

    private static readonly EngineProduct Sp001 = new(Guid.NewGuid(), "SP001", 10_000, Bottle,
        [new(Bottle, "CHAI", 1), new(Carton, "THUNG", 24)], Attributes(("PRODUCT_GROUP", ["TET"])));
    private static readonly EngineProduct Sp002 = new(Guid.NewGuid(), "SP002", 10_000, Bottle,
        [new(Bottle, "CHAI", 1), new(Carton, "THUNG", 24)], Attributes(("PRODUCT_GROUP", ["TET"])));
    private static readonly EngineProduct Sp005 = new(Guid.NewGuid(), "SP005", 10_000, Bottle,
        [new(Bottle, "CHAI", 1)], Attributes());
    private static readonly EngineProduct Sp009 = new(Guid.NewGuid(), "SP009", 20_000, Box,
        [new(Box, "HOP", 1)], Attributes());
    private static readonly EngineProduct Sp012 = new(Guid.NewGuid(), "SP012", 10_000, Packet,
        [new(Packet, "GOI", 1), new(Carton, "THUNG", 30)], Attributes(("PRODUCT_GROUP", ["BEP"])));
    private static readonly EngineProduct Sp015 = new(Guid.NewGuid(), "SP015", 42_000, Box,
        [new(Box, "HOP", 1)], Attributes(("PRODUCT_GROUP", ["TET"])));
    private static readonly EngineProduct Sp016 = new(Guid.NewGuid(), "SP016", 5_000, Packet,
        [new(Packet, "GOI", 1)], Attributes());
    private static readonly EngineProduct Sp020 = new(Guid.NewGuid(), "SP020", 10_000, Kilogram,
        [new(Kilogram, "KG", 1)], Attributes(("PRODUCT_GROUP", ["BEP"])));
    private static readonly EngineProduct[] Products = [Sp001, Sp002, Sp005, Sp009, Sp012, Sp015, Sp016, Sp020];
    private static readonly PromotionEngine Engine = new(new(), new());

    private static IReadOnlyDictionary<string, IReadOnlyList<DimensionValue>> Attributes(
        params (string Dimension, string[] Codes)[] values) =>
        values.ToDictionary(value => value.Dimension, value => (IReadOnlyList<DimensionValue>)
            value.Codes.Select(code => new DimensionValue(Guid.NewGuid(), code)).ToArray());

    private static EngineLine Line(int idx, decimal quantity, decimal price, EngineProduct? product = null, Guid? unit = null)
    {
        product ??= Sp001;
        return new(idx, product, unit ?? product.BaseUomId, quantity, price);
    }

    private static EngineOrder Order(params EngineLine[] lines) => new(
        OrderDate, null, Company, SalesPerson,
        Attributes(("COMPANY", ["NPP1"]), ("CUSTOMER", ["KH001"]), ("CUSTOMER_PRICE_CLASS", ["GOLD"]),
            ("SALES_PERSON", ["NV01"])),
        lines.Length == 0 ? [Line(1, 1, 100_000)] : lines);

    private static RuleNode Predicate(string dimension, string[] codes, string? unit = null, string op = "IN") =>
        new("PREDICATE", Dimension: dimension, Operator: op, UomCode: unit,
            Values: codes.Select(code => new RuleValue(Code: code)).ToArray());

    private static RuleNode ProductRule(string unit = "BASE", params string[] codes) =>
        Predicate("PRODUCT", codes.Length == 0 ? ["SP001"] : codes, unit);

    private sealed record Tier(decimal Threshold, decimal Discount = 0, decimal Gift = 0, int MaxCount = 0,
        decimal Cap = 0, EngineProduct? GiftProduct = null, Guid? GiftUnit = null);

    private static EngineOffer Offer(PromoBy promo = PromoBy.A, BreakBy by = BreakBy.A,
        PromotionType type = PromotionType.D, Tier[]? tiers = null, RuleNode? rule = null,
        string code = "A", PromotionStatus status = PromotionStatus.Completed)
    {
        var program = new PromotionProgram(Guid.NewGuid())
        {
            Code = code, Description = code, PromotionType = type, PromoBy = promo, BreakBy = by,
            FromDate = ProgramStart, ToDate = ProgramEnd, PromoEndDate = true
        };
        if (rule is not null)
            program.SetRules(JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, rule), PromotionRules.Json), "");

        switch (status)
        {
            case PromotionStatus.Completed:
                program.Complete();
                break;
            case PromotionStatus.PendingApproval:
                program.Submit(null, null, OrderDate.ToDateTime(TimeOnly.MinValue), requiresApproval: true);
                break;
            case PromotionStatus.Rejected:
                program.Submit(null, null, OrderDate.ToDateTime(TimeOnly.MinValue), requiresApproval: true);
                program.FinishApproval(false);
                break;
            case PromotionStatus.Cancelled:
                program.Complete();
                program.Cancel();
                break;
        }

        var breaks = new List<PromotionBreak>();
        var gifts = new List<PromotionFreeItem>();
        foreach (var tier in tiers ?? [new(50_000, Discount: 10_000)])
        {
            var promotionBreak = new PromotionBreak(Guid.NewGuid())
            {
                PromotionProgramId = program.Id, Idx = breaks.Count + 1, Description = $"Mức {breaks.Count + 1}",
                BreakValue = tier.Threshold, Discount = tier.Discount, MaxCount = tier.MaxCount, UpperLimit = tier.Cap
            };
            breaks.Add(promotionBreak);
            if (tier.Gift > 0)
                gifts.Add(Gift(promotionBreak, tier.GiftProduct ?? Sp001, tier.Gift, tier.GiftUnit));
        }

        return new(program, breaks, gifts, new HashSet<Guid>());
    }

    private static PromotionFreeItem Gift(PromotionBreak tier, EngineProduct product, decimal quantity, Guid? unit = null) =>
        new(Guid.NewGuid())
        {
            PromotionProgramId = tier.PromotionProgramId, PromotionBreakId = tier.Id,
            ProductId = product.Id, UomId = unit ?? product.BaseUomId, Quantity = quantity
        };

    private static EngineStock Stock(EngineProduct product, decimal quantity, Guid? warehouse = null, Guid? company = null) =>
        new(Guid.NewGuid(), product.Id, warehouse ?? Warehouse, company ?? Company, quantity);

    private static EngineResources Resources(IReadOnlyList<EngineStock>? stock = null, params EngineBudget[] budgets) =>
        new(Products.ToDictionary(product => product.Id),
            stock ?? Products.Select(product => Stock(product, 10_000)).ToArray(),
            budgets.ToDictionary(budget => budget.Budget.Id));

    private static EngineResult Calculate(EngineOrder order, params EngineOffer[] offers) =>
        Engine.Calculate(order, offers, Resources());

    private static EngineAward OnlyAward(EngineResult result, EngineOffer offer)
    {
        var applied = Assert.Single(result.Applied, applied => applied.ProgramId == offer.Program.Id);
        return Assert.Single(applied.Awards);
    }

    private static EngineRejected Rejected(EngineResult result, EngineOffer offer, PromotionReason reason)
    {
        Assert.DoesNotContain(result.Applied, applied => applied.ProgramId == offer.Program.Id);
        var rejection = Assert.Single(result.Rejected, rejection => rejection.ProgramId == offer.Program.Id);
        Assert.Equal(reason, rejection.Reason);
        return rejection;
    }

    private static PromotionRejectionTrace Below(EngineResult result, EngineOffer offer, PromotionReason reason,
        decimal actual, decimal required)
    {
        var trace = Assert.IsType<PromotionRejectionTrace>(Rejected(result, offer, reason).Trace);
        Assert.Equal(actual, trace.Actual);
        Assert.Equal(required, trace.Required);
        return trace;
    }

    private static decimal GiftQuantity(EngineResult result) =>
        result.Applied.SelectMany(applied => applied.Awards).SelectMany(award => award.Gifts).Sum(gift => gift.Quantity);

    private static void AppliedInOrder(EngineResult result, params EngineOffer[] offers) =>
        Assert.Equal(offers.Select(offer => offer.Program.Id), result.Applied.Select(applied => applied.ProgramId));
}
