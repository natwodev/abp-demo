using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AbpDemo.Localization;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.Localization;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

internal sealed partial class PromotionWorkbook(IStringLocalizer<AbpDemoResource> localizer, PromotionReferences refs)
{
    private static readonly Layout Programs = new("Programs",
        ["Key", "Code", "Description", "Type", "ApplyFor", "PromoBy", "BreakBy", "HasEnd", "From", "To", "Priority",
         "Selection", "Group", "AutoGift", "Only", "FirstCustomer", "FirstPromo", "Deduct", "Popup",
         "Suggest", "Threshold", "ThresholdValue", "Explanation"]);
    private static readonly Layout Tiers = new("Tiers",
        ["Key", "Tier", "Description", "BreakValue", "Discount", "MaxCount", "Cap", "Budget", "Threshold", "ThresholdValue"]);
    private static readonly Layout Gifts = new("Gifts",
        ["Key", "Tier", "Sequence", "Product", "Uom", "Quantity", "Warehouse", "Location"]);
    private static readonly Layout Rules = new("Rules",
        ["Key", "Node", "NodeType", "Dimension", "Operator", "Uom", "Values", "ValueQuantities", "ValueUnits", "Names", "IdentityCodes"]);
    private static readonly Layout Exclusions = new("Exclusions", ["Key", "ExcludedCode"]);
    private static readonly Layout[] DataSheets = [Programs, Tiers, Gifts, Rules, Exclusions];
    internal const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public IRemoteStreamContent Write(IEnumerable<PromotionDto> programs, Func<PromotionDto, string> explain, string fileName)
    {
        using var workbook = new XLWorkbook();
        var sheets = DataSheets.ToDictionary(x => x, x => AddSheet(workbook, x));
        var lists = AddCatalog(workbook);
        AddInstructions(workbook);
        AddDropdowns(workbook, sheets, lists);

        var programIndex = 4;
        var tierIndex = 4;
        var giftIndex = 4;
        var ruleIndex = 4;
        var exclusionIndex = 4;
        foreach (var p in programs)
        {
            WriteRow(sheets[Programs], programIndex++, p.Code, p.Code, p.Description, p.PromotionType, p.ApplyFor,
                p.PromoBy, p.BreakBy, p.PromoEndDate, p.FromDate, p.ToDate, p.PromoPriorityOrder, p.SelectionMode,
                EncodeOptional(p.ExclusivityGroupCode), p.AutoAddFreeItem, p.ApplyOnlyThisPromo, p.FirstOrderByCustomer,
                p.FirstOrderByPromoProgram, p.DeductDiscountedAmountOfQuantity, p.PopupToSelectFreeItem,
                p.AllowInSuggestions, p.SuggestionThresholdType, p.SuggestionThresholdValue, explain(p));
            foreach (var tier in p.Breaks)
            {
                WriteRow(sheets[Tiers], tierIndex++, p.Code, tier.Idx, tier.Description, tier.BreakValue,
                    tier.Discount, tier.MaxCount, tier.UpperLimit, Code("BUDGET", tier.PromotionBudgetId),
                    tier.SuggestedThresholdType, tier.SuggestedThresholdValue);
                foreach (var gift in tier.FreeItems)
                    WriteRow(sheets[Gifts], giftIndex++, p.Code, tier.Idx, gift.Idx, Code("PRODUCT", gift.ProductId),
                        Code("UOM", gift.UomId), gift.Quantity, Code("WAREHOUSE", gift.WarehouseId),
                        Code("LOCATION", gift.WarehouseLocationId));
            }
            var root = JsonSerializer.Deserialize<RuleTree>(p.RuleTreeJson, PromotionRules.Json)?.Root;
            if (root is not null)
                WriteRule(p.Code, "1", root);
            foreach (var id in p.ExcludedPromotionIds)
                WriteRow(sheets[Exclusions], exclusionIndex++, p.Code, Code("PROMOTION", id));
        }

        var output = new MemoryStream();
        try
        {
            workbook.SaveAs(output);
            output.Position = 0;
            return new RemoteStreamContent(output, fileName, Mime);
        }
        catch
        {
            output.Dispose();
            throw;
        }

        void WriteRule(string key, string path, RuleNode node)
        {
            var dimension = node.Type == "MUST_HAVE" ? "PRODUCT" : node.Dimension;
            var values = node.Values ?? [];
            WriteRow(sheets[Rules], ruleIndex++, key, path, node.Type, node.Dimension, node.Operator, node.UomCode,
                Pack(values.Select(x => x?.Code)), Pack(values.Select(x => x?.Quantity?.ToString(CultureInfo.InvariantCulture))),
                Pack(values.Select(x => x?.UomCode)), Pack(values.Select(x => x?.Name)),
                Pack(values.Select(x => Guid.TryParse(x?.Id, out var id) && dimension is not null
                    ? "@" + (Code(dimension, id) ?? x?.Code ?? throw new InvalidDataException())
                    : x?.Id)));
            var children = node.Children ?? [];
            for (var i = 0; i < children.Count; i++)
                WriteRule(key, $"{path}.{i + 1}", children[i]!);
        }
    }

    public WorkbookRead Read(Stream stream)
    {
        var result = new WorkbookRead();
        XLWorkbook workbook;
        try { workbook = OpenWorkbook(stream); }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or AccessViolationException))
        {
            result.Add(new(Sheet("Programs"), null, null, L("InvalidWorkbook")));
            return result;
        }

        using (workbook)
        {
            var worksheets = new Dictionary<Layout, IXLWorksheet>();
            foreach (var layout in DataSheets)
            {
                if (!workbook.TryGetWorksheet(Sheet(layout.Name), out var sheet))
                {
                    AddIssue(result, layout, null, null, "MissingSheet");
                    continue;
                }
                foreach (var (field, i) in layout.Fields.Select((field, i) => (field, i)))
                {
                    var header = sheet.Cell(2, i + 1);
                    if (field != "Explanation" && (header.HasFormula || header.GetString().Trim() != Header(field)))
                        AddIssue(result, layout, 2, field, "InvalidHeader");
                }
                worksheets.Add(layout, sheet);
            }
            foreach (var name in new[] { "Catalog", "Instructions" })
                if (!workbook.TryGetWorksheet(Sheet(name), out _))
                    result.Add(new(Sheet(name), null, null, L("MissingSheet")));
            if (result.ErrorCount != 0)
                return result;

            var drafts = new Dictionary<string, WorkbookDraft>(StringComparer.OrdinalIgnoreCase);
            var declaredKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var declaredTiers = new HashSet<(string Key, int Tier)>();
            var invalidKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in Rows(Programs).Take(201))
            {
                if (++result.ProgramCount > 200)
                {
                    AddIssue(result, Programs, r.Index, "Code", "TooMany");
                    return result;
                }
                var key = Check(r, () => r.Required("Key"));
                if (key is not null && !declaredKeys.Add(key))
                {
                    AddIssue(result, Programs, r.Index, "Key", "Duplicate");
                    invalidKeys.Add(key);
                    continue;
                }
                var input = Check(r, () => ReadProgram(r));
                if (key is not null && input is not null)
                    drafts.Add(key, new(r.Index, key, input));
            }
            if (result.ProgramCount == 0)
                AddIssue(result, Programs, 4, "Code", "Empty");

            foreach (var r in Rows(Tiers))
            {
                var before = result.ErrorCount;
                var key = ReadChildKey(r, out var draft);
                var index = Check(r, () => r.PositiveInteger("Tier"));
                if (key is null || !declaredKeys.Contains(key))
                    result.HasOrphanTierRows = true;
                if (key is not null && index > 0 && !declaredTiers.Add((key.ToUpperInvariant(), index)))
                    AddIssue(result, Tiers, r.Index, "Tier", "Duplicate");
                var dto = ReadTier(r, index, error => AddIssue(result, Tiers, r.Index, error.Field, error.Key));
                if (MarkInvalid(key, before) && draft is not null)
                    draft.Tiers.Add(index, (r.Index, dto));
            }

            foreach (var r in Rows(Gifts))
            {
                var before = result.ErrorCount;
                var key = ReadChildKey(r, out var draft);
                var tier = Check(r, () => r.PositiveInteger("Tier"));
                if (key is not null && declaredKeys.Contains(key) && tier > 0 &&
                    !declaredTiers.Contains((key.ToUpperInvariant(), tier)))
                    AddIssue(result, Gifts, r.Index, "Tier", "Reference");
                var seq = Check(r, () => r.PositiveInteger("Sequence"));
                var dto = ReadGift(r, seq, error => AddIssue(result, Gifts, r.Index, error.Field, error.Key));
                if (key is null || !declaredKeys.Contains(key))
                    result.HasOrphanGiftRows = true;
                if (draft is not null && result.ErrorCount == before && !draft.Gifts.TryAdd((tier, seq), (r.Index, dto)))
                    AddIssue(result, Gifts, r.Index, "Sequence", "Duplicate");
                MarkInvalid(key, before);
            }

            foreach (var r in Rows(Rules))
            {
                var before = result.ErrorCount;
                var key = ReadChildKey(r, out var draft);
                var path = Check(r, () =>
                {
                    var value = r.Required("Node");
                    return NodePath().IsMatch(value) && value.Count(x => x == '.') <= 9
                        ? value : throw new WorkbookCellError("Node", "InvalidNode");
                });
                var node = Check(r, () => ReadRule(r));
                if (draft is not null && path is not null && node is not null && !draft.Rules.TryAdd(path, (r.Index, node)))
                    AddIssue(result, Rules, r.Index, "Node", "Duplicate");
                MarkInvalid(key, before);
            }

            foreach (var r in Rows(Exclusions))
            {
                var before = result.ErrorCount;
                var key = ReadChildKey(r, out var draft);
                var code = Check(r, () => r.Required("ExcludedCode"));
                if (draft is not null && code is not null && !draft.Exclusions.TryAdd(code, r.Index))
                    AddIssue(result, Exclusions, r.Index, "ExcludedCode", "Duplicate");
                MarkInvalid(key, before);
            }

            foreach (var draft in drafts.Values)
            {
                if (!invalidKeys.Contains(draft.Key))
                {
                    var before = result.ErrorCount;
                    foreach (var (index, (row, tier)) in draft.Tiers.OrderBy(x => x.Key))
                    {
                        if (index != draft.Input.Breaks.Count + 1)
                            AddIssue(result, Tiers, row, "Tier", "Sequence");
                        draft.Input.Breaks.Add(tier);
                        foreach (var (key, (giftRow, gift)) in draft.Gifts.Where(x => x.Key.Tier == index).OrderBy(x => x.Key.Sequence))
                        {
                            if (key.Sequence != tier.FreeItems.Count + 1)
                                AddIssue(result, Gifts, giftRow, "Sequence", "Sequence");
                            tier.FreeItems.Add(gift);
                        }
                    }
                    BuildTree(draft, result);
                    MarkInvalid(draft.Key, before);
                }
                draft.HasRowErrors = invalidKeys.Contains(draft.Key);
                result.Drafts.Add(draft);
            }
            return result;

            IEnumerable<ReadRow> Rows(Layout layout) => worksheets[layout].RowsUsed(XLCellsUsedOptions.Contents)
                .Where(row => row.RowNumber() >= 4 && layout.Fields.Select((f, i) => (f, i)).Any(c =>
                    c.f != "Explanation" && !row.Cell(c.i + 1).IsEmpty(XLCellsUsedOptions.Contents)))
                .Select(row => new ReadRow(layout, row));

            T? Check<T>(ReadRow row, Func<T> read)
            {
                try { return read(); }
                catch (WorkbookCellError error)
                {
                    AddIssue(result, row.Layout, row.Index, error.Field, error.Key);
                    return default;
                }
            }

            string? ReadChildKey(ReadRow row, out WorkbookDraft? draft)
            {
                var key = Check(row, () => row.Required("Key"));
                if (key is not null && !declaredKeys.Contains(key))
                    AddIssue(result, row.Layout, row.Index, "Key", "Reference");
                draft = key is null ? null : drafts.GetValueOrDefault(key);
                return key;
            }

            bool MarkInvalid(string? key, int before)
            {
                if (result.ErrorCount == before)
                    return true;
                if (key is not null)
                    invalidKeys.Add(key);
                return false;
            }
        }
    }

    private void AddIssue(WorkbookRead read, Layout layout, int? row, string? field, string key)
        => read.Add(new(Sheet(layout.Name), row, field is null ? null : Header(field), L(key)));

    public void AddCodeIssue(WorkbookRead read, WorkbookDraft draft, string key)
        => AddIssue(read, Programs, draft.Row, "Code", key);

    public void AddExclusionIssue(WorkbookRead read, int row)
        => AddIssue(read, Exclusions, row, "ExcludedCode", "Reference");

    public void AddNoConditionWarning(WorkbookRead read, WorkbookDraft draft, string code) =>
        read.Warn(new(Sheet(Programs.Name), draft.Row, Header("Code"),
            string.Format(CultureInfo.CurrentCulture, L("NoCondition"), code)));

    public void AddBusinessIssue(WorkbookRead read, WorkbookDraft draft, string code, string message,
        int? tierIndex, int? giftIndex, string? path, string? field)
    {
        var (layout, row, column) = code switch
        {
            "AbpDemo:PromotionBreakInvalid" => (Tiers, draft.Tiers.GetValueOrDefault(tierIndex ?? 0).Row, field ?? "BreakValue"),
            "AbpDemo:PromotionFields" => (Programs, draft.Row, field ?? "Code"),
            "AbpDemo:PromotionBreakBudget" => (Tiers, draft.Tiers.GetValueOrDefault(tierIndex ?? 0).Row, "Budget"),
            "AbpDemo:PromotionBreakGiftRequired" => (Tiers, draft.Tiers.GetValueOrDefault(tierIndex ?? 0).Row, "Tier"),
            "AbpDemo:PromotionGiftInvalid" => (Gifts, draft.Gifts.GetValueOrDefault((tierIndex ?? 0, giftIndex ?? 0)).Row, "Product"),
            "AbpDemo:PromotionDates" => (Programs, draft.Row, "To"),
            "AbpDemo:PromotionThreshold" when tierIndex.HasValue =>
                (Tiers, draft.Tiers.GetValueOrDefault(tierIndex.Value).Row, "ThresholdValue"),
            "AbpDemo:PromotionThreshold" => (Programs, draft.Row, "ThresholdValue"),
            _ when path is not null => (Rules, draft.Rules.GetValueOrDefault(ConvertPath(path)).Row, "Node"),
            _ => (Programs, draft.Row, "Code")
        };
        read.Add(new(Sheet(layout.Name), row == 0 ? null : row, Header(column), message));
    }

    private static string ConvertPath(string path) => "1" + string.Concat(Regex.Matches(path, @"\[(\d+)\]")
        .Select(x => "." + (int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture) + 1)));

    private SavePromotionDto ReadProgram(ReadRow r) => new()
    {
        Code = r.Required("Code"), Description = r.Required("Description"), PromotionType = r.Enum<PromotionType>("Type"),
        ApplyFor = r.Text("ApplyFor"), PromoBy = r.Enum<PromoBy>("PromoBy"), BreakBy = r.Enum<BreakBy>("BreakBy"),
        PromoEndDate = r.Bool("HasEnd"), FromDate = r.Date("From") ?? throw new WorkbookCellError("From", "Required"),
        ToDate = r.Date("To"), PromoPriorityOrder = r.Integer("Priority", 100), SelectionMode = r.Enum<SelectionMode>("Selection", optional: true),
        ExclusivityGroupCode = DecodeOptional(r.Text("Group")), AutoAddFreeItem = r.Bool("AutoGift"),
        ApplyOnlyThisPromo = r.Bool("Only"), FirstOrderByCustomer = r.Bool("FirstCustomer"),
        FirstOrderByPromoProgram = r.Bool("FirstPromo"), DeductDiscountedAmountOfQuantity = r.Bool("Deduct"),
        PopupToSelectFreeItem = r.Bool("Popup"), AllowInSuggestions = r.Bool("Suggest"),
        SuggestionThresholdType = r.OptionalEnum<ThresholdType>("Threshold"), SuggestionThresholdValue = r.Decimal("ThresholdValue")
    };

    private PromotionBreakDto ReadTier(ReadRow r, int index, Action<WorkbookCellError> issue) => new()
    {
        Idx = index, Description = ReadCell(() => r.Required("Description"), issue) ?? "",
        BreakValue = ReadCell(() => r.Decimal("BreakValue") ?? throw new WorkbookCellError("BreakValue", "Required"), issue),
        Discount = ReadCell(() => r.Decimal("Discount") ?? 0, issue),
        MaxCount = ReadCell(() => r.Integer("MaxCount"), issue),
        UpperLimit = ReadCell(() => r.Decimal("Cap") ?? 0, issue),
        PromotionBudgetId = ReadCell(() => ReferenceId(r, "Budget", "BUDGET"), issue),
        SuggestedThresholdType = ReadCell(() => r.OptionalEnum<ThresholdType>("Threshold"), issue),
        SuggestedThresholdValue = ReadCell(() => r.Decimal("ThresholdValue"), issue)
    };

    private PromotionFreeItemDto ReadGift(ReadRow r, int idx, Action<WorkbookCellError> issue) => new()
    {
        Idx = idx,
        ProductId = ReadCell(() => ReferenceId(r, "Product", "PRODUCT", required: true)!.Value, issue),
        UomId = ReadCell(() => ReferenceId(r, "Uom", "UOM", required: true)!.Value, issue),
        Quantity = ReadCell(() => r.Decimal("Quantity") ?? throw new WorkbookCellError("Quantity", "Required"), issue),
        WarehouseId = ReadCell(() => ReferenceId(r, "Warehouse", "WAREHOUSE"), issue),
        WarehouseLocationId = ReadCell(() => ReferenceId(r, "Location", "LOCATION"), issue)
    };

    private static T? ReadCell<T>(Func<T> read, Action<WorkbookCellError> issue)
    {
        try { return read(); }
        catch (WorkbookCellError error)
        {
            issue(error);
            return default;
        }
    }

    private Guid? ReferenceId(ReadRow r, string field, string kind, bool required = false)
    {
        var code = required ? r.Required(field) : r.Text(field);
        if (code is null)
            return null;
        return refs.Find(kind, code)?.Id ?? throw new WorkbookCellError(field, "Reference");
    }

    private RuleNode ReadRule(ReadRow r)
    {
        var type = r.Required("NodeType").ToUpperInvariant();
        if (type is not ("ALL" or "ANY" or "NOT" or "PREDICATE" or "MUST_HAVE"))
            throw new WorkbookCellError("NodeType", "InvalidOption");
        var dim = r.Text("Dimension");
        var unit = r.Text("Uom");
        var op = r.Text("Operator");
        if (type is "ALL" or "ANY" or "NOT")
            return new(type, []);
        var codes = Unpack(r.RawText("Values"));
        var quantities = Unpack(r.RawText("ValueQuantities"));
        var units = Unpack(r.RawText("ValueUnits"));
        var names = Unpack(r.RawText("Names"));
        var ids = Unpack(r.RawText("IdentityCodes"));
        var count = Math.Max(codes.Count, ids.Count);
        if (new[] { quantities.Count, units.Count, names.Count }.Any(x => x > count))
            throw new WorkbookCellError("Values", "ValueCount");
        var kind = type == "MUST_HAVE" ? "PRODUCT" : dim ?? "";
        var values = new List<RuleValue?>();
        for (var i = 0; i < count; i++)
        {
            var code = codes.ElementAtOrDefault(i)?.Trim();
            var id = ids.ElementAtOrDefault(i)?.Trim();
            if (id?.StartsWith('@') == true)
                id = refs.Find(kind, id[1..])?.Id?.ToString() ?? throw new WorkbookCellError("IdentityCodes", "Reference");
            else if (!string.IsNullOrEmpty(code ?? id) && kind is not ("DATE_RANGE" or "TIME_OF_DAY") &&
                     refs.Find(kind, (code ?? id)!) is null)
                throw new WorkbookCellError("Values", "Reference");
            var quantity = quantities.ElementAtOrDefault(i);
            var valueUnit = units.ElementAtOrDefault(i)?.Trim();
            if (valueUnit is not (null or PromotionRules.BaseUom) && refs.Find("UOM", valueUnit) is null)
                throw new WorkbookCellError("ValueUnits", "Reference");
            values.Add(new(id, code, names.ElementAtOrDefault(i),
                quantity is null ? null : ReadRow.ParseDecimal(quantity.Trim(), "ValueQuantities"), valueUnit));
        }
        if (unit is not (null or PromotionRules.BaseUom) && refs.Find("UOM", unit) is null)
            throw new WorkbookCellError("Uom", "Reference");
        return new(type, Dimension: dim, Operator: op, UomCode: unit, Values: values);
    }

    private void BuildTree(WorkbookDraft draft, WorkbookRead result)
    {
        if (draft.Rules.Count == 0)
            return;
        var children = draft.Rules.Keys.Where(x => x.Contains('.')).ToLookup(x => x[..x.LastIndexOf('.')]);
        if (!draft.Rules.ContainsKey("1"))
        {
            AddIssue(result, Rules, draft.Rules.Values.First().Row, "Node", "InvalidNode");
            return;
        }
        foreach (var parent in children)
        {
            if (!draft.Rules.TryGetValue(parent.Key, out var found) || found.Node.Children is null)
                AddIssue(result, Rules, draft.Rules[parent.First()].Row, "Node", "InvalidNode");
            else if (OrderedChildren(parent.Key).Where((x, i) => x != $"{parent.Key}.{i + 1}").Any())
                AddIssue(result, Rules, found.Row, "Node", "Sequence");
        }
        draft.Input.RuleTreeJson = JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, Build("1")), PromotionRules.Json);

        IEnumerable<string> OrderedChildren(string path) => children[path].OrderBy(x => x.Length).ThenBy(x => x, StringComparer.Ordinal);
        RuleNode Build(string path)
        {
            var node = draft.Rules[path].Node;
            return node.Children is null ? node : node with { Children = OrderedChildren(path).Select(Build).ToList() };
        }
    }

    private IXLWorksheet AddSheet(XLWorkbook workbook, Layout layout)
    {
        var sheet = workbook.AddWorksheet(Sheet(layout.Name));
        Decorate(sheet, layout.Fields.Length);
        for (var i = 0; i < layout.Fields.Length; i++)
        {
            var field = layout.Fields[i];
            sheet.Cell(2, i + 1).Value = Header(field);
            var hint = L("Hint:" + field);
            if (hint != "Excel:Hint:" + field)
                sheet.Cell(3, i + 1).Value = hint;
            var column = sheet.Column(i + 1);
            column.Width = field is "Description" or "Explanation" or "Names" ? 40 : 20;
            if (field is "Node" or "Values" or "ValueUnits" or "IdentityCodes" or "Code" or "Key" or "ExcludedCode")
                column.Style.NumberFormat.Format = "@";
        }
        return sheet;
    }

    private Dictionary<string, IXLRange> AddCatalog(XLWorkbook workbook)
    {
        var sheet = workbook.AddWorksheet(Sheet("Catalog"));
        var result = new Dictionary<string, IXLRange>();
        var kinds = new List<(string Code, string Label, IEnumerable<PromotionReference> Rows)>
        {
            ("Type", Header("Type"), EnumRows<PromotionType>()), ("PromoBy", Header("PromoBy"), EnumRows<PromoBy>()),
            ("BreakBy", Header("BreakBy"), EnumRows<BreakBy>()), ("Selection", Header("Selection"), EnumRows<SelectionMode>()),
            ("Threshold", Header("Threshold"), EnumRows<ThresholdType>()),
            ("Bool", L("YesNo"), [new(null, "TRUE", L("Yes")), new(null, "FALSE", L("No"))]),
            ("NodeType", Header("NodeType"), Options(["ANY", "ALL", "NOT", "PREDICATE", "MUST_HAVE"], "Excel:NodeType:")),
            ("Operator", Header("Operator"), Options(["IN", "NOT_IN", "MATCH", "EXISTS"], "Operator:")),
            ("Dimension", Header("Dimension"), Options(PromotionRules.Dimensions.Select(x => x.Code), "Dimension:")),
            ("UOM", Header("Uom"), refs.Rows("UOM").Prepend(new(null, PromotionRules.BaseUom, localizer["Uom:BASE"]))),
            ("WAREHOUSE", Header("Warehouse"), refs.Rows("WAREHOUSE")),
            ("BUDGET", Header("Budget"), refs.Rows("BUDGET")),
            ("PROMOTION", Header("Code"), refs.Rows("PROMOTION"))
        };
        kinds.AddRange(PromotionRules.Dimensions.Where(x => x.Type != DimensionType.Computed || x.Code == "DAY_OF_WEEK")
            .Select(x => (x.Code, localizer["Dimension:" + x.Code].Value, refs.Rows(x.Code))));
        Decorate(sheet, kinds.Count * 2);
        foreach (var (kind, label, rows) in kinds)
        {
            var col = 2 * result.Count + 1;
            sheet.Cell(2, col).Value = label;
            sheet.Cell(2, col + 1).Value = Header("Description");
            sheet.Cell(3, col).Value = L("CatalogCode");
            var idx = 4;
            foreach (var row in rows)
            {
                sheet.Cell(idx, col).Value = row.Code;
                sheet.Cell(idx++, col + 1).Value = row.Name;
            }
            sheet.Column(col).Width = 20;
            sheet.Column(col + 1).Width = 34;
            result[kind] = sheet.Range(4, col, Math.Max(idx - 1, 4), col);
        }
        return result;

        IEnumerable<PromotionReference> EnumRows<T>() where T : struct, Enum =>
            Options(Enum.GetNames<T>(), "Enum:" + typeof(T).Name + ".");
        IEnumerable<PromotionReference> Options(IEnumerable<string> codes, string prefix) =>
            codes.Select(x => new PromotionReference(null, x, localizer[prefix + x].Value));
    }

    private void AddInstructions(XLWorkbook workbook)
    {
        var sheet = workbook.AddWorksheet(Sheet("Instructions"));
        Decorate(sheet, 2);
        sheet.Cell(2, 1).Value = L("Topic");
        sheet.Cell(2, 2).Value = Header("Description");
        sheet.Cell(3, 2).Value = L("Hints");
        var row = 4;
        foreach (var topic in new[] { "Layout", "Keys", "Conditions", "Numbers", "Dates", "Limits", "Overwrite", "Example" })
            WriteRow(sheet, row++, L("Topic:" + topic), L("Instruction:" + topic));
        sheet.Column(1).Width = 25;
        sheet.Column(2).Width = 110;
        sheet.RangeUsed()!.Style.Alignment.WrapText = true;
        sheet.Rows(4, row - 1).AdjustToContents();
    }

    private static void AddDropdowns(XLWorkbook workbook, Dictionary<Layout, IXLWorksheet> sheets,
        Dictionary<string, IXLRange> lists)
    {
        foreach (var (kind, range) in lists)
            workbook.DefinedNames.Add("PromotionList_" + kind, range);
        Add(Programs, "Type", "Type");
        Add(Programs, "PromoBy", "PromoBy");
        Add(Programs, "BreakBy", "BreakBy");
        Add(Programs, "Selection", "Selection");
        Add(Programs, "Threshold", "Threshold");
        foreach (var field in new[] { "HasEnd", "AutoGift", "Only", "FirstCustomer", "FirstPromo", "Deduct", "Popup", "Suggest" })
            Add(Programs, field, "Bool");
        Add(Tiers, "Budget", "BUDGET");
        Add(Tiers, "Threshold", "Threshold");
        Add(Gifts, "Product", "PRODUCT");
        Add(Gifts, "Uom", "UOM");
        Add(Gifts, "Warehouse", "WAREHOUSE");
        Add(Gifts, "Location", "LOCATION");
        Add(Rules, "NodeType", "NodeType");
        Add(Rules, "Dimension", "Dimension");
        Add(Rules, "Operator", "Operator");
        Add(Rules, "Uom", "UOM");
        // Exclusions can also contain keys for new programs within this workbook.
        void Add(Layout layout, string field, string list)
        {
            var col = Array.IndexOf(layout.Fields, field) + 1;
            var validation = sheets[layout].Range(4, col, layout == Programs ? 503 : 10003, col).CreateDataValidation();
            validation.IgnoreBlanks = true;
            validation.List("=PromotionList_" + list, inCellDropdown: true);
            validation.ShowErrorMessage = false;
        }
    }

    internal static XLWorkbook OpenWorkbook(Stream stream)
    {
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            if (zip.Entries.Count > 4096 || zip.Entries.Sum(x => (decimal)x.Length) > 128 * 1024 * 1024)
                throw new InvalidDataException();
        stream.Position = 0;
        using (var package = SpreadsheetDocument.Open(stream, isEditable: false))
            if (package.DocumentType != SpreadsheetDocumentType.Workbook)
                throw new InvalidDataException();
        stream.Position = 0;
        return new XLWorkbook(stream);
    }

    internal static void Decorate(IXLWorksheet sheet, int columns)
    {
        var title = sheet.Range(1, 1, 1, columns);
        title.Merge();
        title.FirstCell().Value = sheet.Name;
        title.Style.Font.Bold = true;
        title.Style.Font.FontSize = 15;
        var header = sheet.Range(2, 1, 2, columns).Style;
        header.Font.Bold = true;
        header.Fill.BackgroundColor = XLColor.FromHtml("#D8E8F7");
        sheet.Range(3, 1, 3, columns).Style.Alignment.WrapText = true;
        sheet.Row(3).Height = 34;
        sheet.SheetView.FreezeRows(3);
    }

    internal static void WriteRow(IXLWorksheet sheet, int row, params object?[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            var cell = sheet.Cell(row, i + 1);
            switch (values[i])
            {
                case null: break;
                case bool flag: cell.Value = flag; break;
                case int integer: cell.Value = integer; break;
                case decimal number when (decimal)(double)number == number: cell.Value = (double)number; break;
                case decimal number: cell.Value = number.ToString(CultureInfo.InvariantCulture); break;
                case DateOnly date:
                    cell.Value = date.ToDateTime(TimeOnly.MinValue);
                    cell.Style.DateFormat.Format = "dd/mm/yyyy";
                    break;
                default: cell.Value = values[i]!.ToString()!; break;
            }
        }
    }

    private string? Code(string kind, Guid? id) => id.HasValue ? refs.Find(kind, id.Value)?.Code : null;
    private string L(string key) => localizer["Excel:" + key];
    private string Sheet(string key) => L("Sheet:" + key);
    private string Header(string key) => L("Field:" + key);

    private static string? EncodeOptional(string? value) =>
        value is null ? null : value == "" || value.StartsWith('\\') ? "\\" + value : value;
    private static string? DecodeOptional(string? value) => value?.StartsWith('\\') == true ? value[1..] : value;

    private static string Pack(IEnumerable<string?> values) => string.Join(";", values.Select(x => x switch
    {
        null => @"\0",
        "" => @"\e",
        _ => x.Replace(@"\", @"\\").Replace(";", @"\;")
    }));

    private static List<string?> Unpack(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return [];
        var result = new List<string?>();
        var token = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                token.Append(value[i]);
                token.Append(value[++i]);
            }
            else if (value[i] == ';')
                TakeToken();
            else
                token.Append(value[i]);
        }
        TakeToken();
        return result;

        void TakeToken()
        {
            var raw = token.ToString();
            result.Add(raw switch { @"\0" or "" => null, @"\e" => "", _ => Regex.Replace(raw, @"\\([;\\])", "$1") });
            token.Clear();
        }
    }

    [GeneratedRegex(@"^1(?:\.[1-9][0-9]{0,3})*$", RegexOptions.CultureInvariant)]
    private static partial Regex NodePath();

    public sealed record Layout(string Name, string[] Fields);
}
