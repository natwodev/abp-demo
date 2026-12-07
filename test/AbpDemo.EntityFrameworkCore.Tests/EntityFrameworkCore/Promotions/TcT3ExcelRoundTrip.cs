using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using ClosedXML.Excel;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Fact]
    public async Task T3_104_All_five_seed_programs_round_trip_without_losing_business_data()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var expectedCodes = new[] { "KM-HET-HAN", "TET27-COMBO", "TET27-NGK", "TET27-THUNG", "TET27-VANG" };
        var originals = new List<PromotionDto>();
        foreach (var code in expectedCodes)
            originals.Add(await FindProgramAsync(code));
        using var export = await Excel.ExportAsync(new());
        using var book = new XLWorkbook(export.GetStream());
        Assert.Equal(expectedCodes, ProgramCodes(book).Order());
        RenameProgramCodes(book, "T3RT-");
        var payload = WorkbookBytes(book);
        var checkedWorkbook = await CheckWorkbookAsync(payload);
        Assert.True(checkedWorkbook.IsValid, FormatIssues(checkedWorkbook));
        Assert.Equal(5, checkedWorkbook.ProgramCount);
        var importedWorkbook = await ImportAsync(payload);
        Assert.True(importedWorkbook.IsValid, FormatIssues(importedWorkbook));
        Assert.Equal(5, importedWorkbook.ImportedCount);

        foreach (var original in originals)
        {
            var imported = await FindProgramAsync("T3RT-" + original.Code);
            Assert.Equal(PromotionStatus.Open, imported.Status);
            await AssertRoundTripAsync(original, imported);
            var unchanged = await FindProgramAsync(original.Code);
            Assert.Equal((original.Id, original.Status, original.ConcurrencyStamp),
                (unchanged.Id, unchanged.Status, unchanged.ConcurrencyStamp));
            await AssertRoundTripAsync(original, unchanged);
        }
    }

    [Fact]
    public async Task T3_105_Excel_round_trip_preserves_nested_rule_tree_and_must_have_items()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = Draft("T3-105-ORIGINAL");
        draft.PromotionType = PromotionType.L;
        draft.RuleTreeJson = RuleJson(new("ALL", [
            Predicate("PRODUCT", ["SP001", "SP002"], "THUNG"),
            new("NOT", [Predicate("CUSTOMER_PRICE_CLASS", ["SILVER"])]),
            new("MUST_HAVE", Values: [new(Code: "SP001", Quantity: 1, UomCode: "THUNG"),
                new(Code: "SP015", Quantity: 2, UomCode: "HOP")])
        ]));
        var original = await Programs.CreateAsync(draft);
        using var export = await Excel.ExportOneAsync(original.Id);
        using var book = new XLWorkbook(export.GetStream());
        var rules = book.Worksheet(RuleSheet).RowsUsed().Where(row => row.RowNumber() >= 4)
            .ToDictionary(row => row.Cell(2).GetString());
        Assert.Equal(new[] { "1", "1.1", "1.1.1", "1.1.2", "1.1.2.1", "1.1.3" }, rules.Keys);
        Assert.Equal("THUNG", rules["1.1.1"].Cell(6).GetString());
        Assert.Equal("SP001;SP002", rules["1.1.1"].Cell(7).GetString());
        Assert.Equal("SILVER", rules["1.1.2.1"].Cell(7).GetString());
        Assert.Equal("SP001;SP015", rules["1.1.3"].Cell(7).GetString());
        Assert.Equal("1;2", rules["1.1.3"].Cell(8).GetString());
        Assert.Equal("THUNG;HOP", rules["1.1.3"].Cell(9).GetString());

        RenameProgramCodes(book, "COPY-");
        await ImportValidAsync(book, 1);
        await AssertRoundTripAsync(original, await FindProgramAsync("COPY-" + original.Code));
    }

    [Fact]
    public async Task T3_106_Excel_round_trip_retains_optional_tier_and_program_settings()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var seed = await FindProgramAsync("TET27-COMBO");
        var draft = await Programs.GetDuplicateAsync(seed.Id);
        draft.Code = "T3-106";
        draft.PromoPriorityOrder = 17;
        draft.SelectionMode = SelectionMode.BestDeal;
        draft.ExclusivityGroupCode = "T3-GROUP";
        draft.FirstOrderByCustomer = true;
        draft.FirstOrderByPromoProgram = true;
        draft.AllowInSuggestions = true;
        draft.DeductDiscountedAmountOfQuantity = true;
        draft.SuggestionThresholdType = ThresholdType.Percent;
        draft.SuggestionThresholdValue = 70;
        var tier = Assert.Single(draft.Breaks);
        tier.UpperLimit = 45_000;
        tier.MaxCount = 2;
        tier.SuggestedThresholdType = ThresholdType.Amount;
        tier.SuggestedThresholdValue = 125_000;
        var budget = Assert.Single(await Lookups.GetBudgetsAsync(draft.PromoBy, draft.FromDate), x => x.Code == "NS-TIEN");
        tier.PromotionBudgetId = budget.Id;
        var gift = Assert.Single(tier.FreeItems);
        gift.WarehouseId = (await Lookups.GetWarehousesAsync(gift.ProductId)).First().Id!.Value;
        gift.WarehouseLocationId = (await Lookups.GetLocationsAsync(gift.WarehouseId.Value)).First().Id!.Value;

        var original = await Programs.CreateAsync(draft);
        Assert.Equal(17, original.PromoPriorityOrder);
        Assert.Equal(SelectionMode.BestDeal, original.SelectionMode);
        Assert.Equal("T3-GROUP", original.ExclusivityGroupCode);
        Assert.True(original.FirstOrderByCustomer);
        Assert.True(original.FirstOrderByPromoProgram);
        Assert.True(original.AllowInSuggestions);
        Assert.True(original.DeductDiscountedAmountOfQuantity);
        Assert.Equal((ThresholdType.Percent, (decimal?)70), (original.SuggestionThresholdType, original.SuggestionThresholdValue));
        var originalTier = Assert.Single(original.Breaks);
        Assert.Equal((45_000m, 2, (Guid?)budget.Id, ThresholdType.Amount, (decimal?)125_000),
            (originalTier.UpperLimit, originalTier.MaxCount, originalTier.PromotionBudgetId,
                originalTier.SuggestedThresholdType, originalTier.SuggestedThresholdValue));
        var originalGift = Assert.Single(originalTier.FreeItems);
        Assert.Equal((gift.WarehouseId, gift.WarehouseLocationId), (originalGift.WarehouseId, originalGift.WarehouseLocationId));

        using var export = await Excel.ExportOneAsync(original.Id);
        using var book = new XLWorkbook(export.GetStream());
        RenameProgramCodes(book, "COPY-");
        await ImportValidAsync(book, 1);
        await AssertRoundTripAsync(original, await FindProgramAsync("COPY-T3-106"));
    }

    [Theory]
    [InlineData("T3-107", true)]
    [InlineData("T3-108", false)]
    public async Task T3_Excel_exclusion_resolves_to_the_correct_program(string tc, bool sameWorkbook)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var b = await Programs.CreateAsync(Draft(tc + "-EX-B"));
        var draft = Draft(tc + "-EX-A");
        draft.ExcludedPromotionIds = [b.Id];
        var a = await Programs.CreateAsync(draft);
        using var export = sameWorkbook
            ? await Excel.ExportAsync(new() { Search = tc + "-EX-" })
            : await Excel.ExportOneAsync(a.Id);
        using var book = new XLWorkbook(export.GetStream());
        foreach (var row in book.Worksheet(ProgramSheet).RowsUsed().Where(row => row.RowNumber() >= 4))
            row.Cell(2).Value = row.Cell(2).GetString().Replace("-EX-", "-NEW-", StringComparison.Ordinal);

        await ImportValidAsync(book, sameWorkbook ? 2 : 1);
        var newA = await FindProgramAsync(tc + "-NEW-A");
        var expectedB = sameWorkbook ? await FindProgramAsync(tc + "-NEW-B") : b;
        Assert.Equal(expectedB.Id, Assert.Single(newA.ExcludedPromotionIds));
        Assert.Equal(b.Id, Assert.Single((await Programs.GetAsync(a.Id)).ExcludedPromotionIds));
    }

    private static void RenameProgramCodes(XLWorkbook book, string prefix)
    {
        foreach (var row in book.Worksheet(ProgramSheet).RowsUsed().Where(row => row.RowNumber() >= 4))
            row.Cell(2).Value = prefix + row.Cell(2).GetString();
    }

    private async Task AssertRoundTripAsync(PromotionDto original, PromotionDto imported)
    {
        Assert.Equal(original.RuleHash, imported.RuleHash);
        Assert.Equal(original.RuleTreeVersion, imported.RuleTreeVersion);
        var before = CanonicalBusinessFields(original);
        var after = CanonicalBusinessFields(imported);
        Assert.True(JsonNode.DeepEquals(before, after), $"{original.Code}: {before}\n{imported.Code}: {after}");

        await WithUnitOfWorkAsync(async () =>
        {
            var ids = new[] { original.Id, imported.Id };
            var products = await Repository<PromotionProduct>().GetListAsync(x => ids.Contains(x.PromotionProgramId));
            var bundles = await Repository<PromotionProductBundle>().GetListAsync(x => ids.Contains(x.PromotionProgramId));
            Assert.Equal(
                products.Where(x => x.PromotionProgramId == original.Id)
                    .Select(x => (x.ProductId, x.UomId, x.MinQuantity)).Order(),
                products.Where(x => x.PromotionProgramId == imported.Id)
                    .Select(x => (x.ProductId, x.UomId, x.MinQuantity)).Order());
            Assert.Equal(
                bundles.Where(x => x.PromotionProgramId == original.Id)
                    .Select(x => (x.ProductId, x.UomId, x.Quantity)).Order(),
                bundles.Where(x => x.PromotionProgramId == imported.Id)
                    .Select(x => (x.ProductId, x.UomId, x.Quantity)).Order());
        });
    }

    private static JsonObject CanonicalBusinessFields(PromotionDto program)
    {
        var fields = JsonSerializer.SerializeToNode((SavePromotionDto)program, PromotionRules.Json)!.AsObject();
        fields.Remove("code");
        fields.Remove("concurrencyStamp");
        fields.Remove("duplicateSourceId");
        foreach (var tier in fields["breaks"]!.AsArray())
        {
            tier!.AsObject().Remove("id");
            foreach (var gift in tier["freeItems"]!.AsArray())
                gift!.AsObject().Remove("id");
        }
        return fields;
    }

    private static string RuleJson(RuleNode group) =>
        JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, new("ANY", [group])), PromotionRules.Json);

    private static RuleNode Predicate(string dimension, string[] codes, string? unit = null) =>
        new("PREDICATE", Dimension: dimension, Operator: "IN", UomCode: unit,
            Values: codes.Select(code => new RuleValue(Code: code)).ToArray());
}
