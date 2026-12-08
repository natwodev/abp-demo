using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbpDemo.Localization;
using ClosedXML.Excel;
using Microsoft.Extensions.Localization;
using Volo.Abp.Content;
using static AbpDemo.Promotions.PromotionWorkbook;

namespace AbpDemo.Promotions;

internal sealed class PromotionBudgetWorkbook(IStringLocalizer<AbpDemoResource> localizer, PromotionBudgetTargetsDto targets)
{
    private static readonly Layout Budgets = new("Budgets",
        ["BudgetCode", "Description", "BudgetTarget", "BudgetUnit", "From", "To", "BudgetTotal"]);
    private static readonly Layout Allocations = new("Allocations", ["Budget", "BudgetTargetCode", "BudgetAllocated"]);
    private static readonly Layout History = new("BudgetHistory",
        ["Budget", "BudgetOrder", "BudgetOrderDate", "BudgetCustomer", "BudgetProgram", "BudgetCost", "BudgetOrderStatus"]);

    public IRemoteStreamContent Write(IReadOnlyList<PromotionBudgetDetailDto> rows, bool template)
    {
        using var book = new XLWorkbook();
        var budgets = AddSheet(book, Budgets, "BudgetAllocated", "BudgetUsed", "BudgetRemaining", "BudgetStatus");
        var allocations = AddSheet(book, Allocations, "BudgetUsed", "BudgetRemaining");
        var history = AddSheet(book, History);
        var catalog = book.AddWorksheet(L("Sheet:Catalog"));
        Decorate(catalog, 8);
        AddOptions(1, "BudgetTarget", Enum.GetValues<BudgetAllocationTarget>().Select(x => (x.ToString(), EnumLabel(x))));
        AddOptions(3, "BudgetUnit", Enum.GetValues<BudgetUnit>().Select(x => (x.ToString(), EnumLabel(x))));
        AddOptions(5, "BudgetCompany", targets.Companies.Select(x => (x.Code, x.Name)));
        AddOptions(7, "BudgetSalesperson", targets.Salespeople.Select(x => (x.Code, x.Name)));

        AddDropdown(budgets, 3, "BudgetTarget", 1, 2);
        AddDropdown(budgets, 4, "BudgetUnit", 3, 3);

        var instructions = book.AddWorksheet(L("Sheet:Instructions"));
        Decorate(instructions, 2);
        WriteRow(instructions, 2, L("Topic"), Header("Description"));
        WriteRow(instructions, 3, null, L("Hints"));
        WriteRow(instructions, 4, L("Topic:Layout"), L("BudgetLayout"));
        WriteRow(instructions, 5, L("Topic:Keys"), L("BudgetKeys"));
        WriteRow(instructions, 6, L("Topic:Numbers"), L("Instruction:Numbers"));
        WriteRow(instructions, 7, L("Topic:Dates"), L("Instruction:Dates"));
        WriteRow(instructions, 8, L("Topic:Limits"), L("BudgetLimits"));
        WriteRow(instructions, 9, L("Topic:Example"), L("BudgetExample"));
        instructions.Column(1).Width = 22;
        instructions.Column(2).Width = 100;
        instructions.RangeUsed()!.Style.Alignment.WrapText = true;
        instructions.Rows(4, 9).Height = 34;

        var budgetRow = 4;
        var allocationRow = 4;
        var historyRow = 4;
        foreach (var row in rows)
        {
            var budget = row.Budget;
            WriteRow(budgets, budgetRow++, budget.Code, budget.Description, budget.AllocateTo, budget.ApplyFor,
                budget.FromDate, budget.ToDate, budget.Total, budget.Allocated, budget.Used, budget.Remaining, EnumLabel(budget.Status));
            foreach (var allocation in row.Allocations)
                WriteRow(allocations, allocationRow++, budget.Code, allocation.Code, allocation.Amount, allocation.Used, allocation.Remaining);
            foreach (var usage in row.History)
                WriteRow(history, historyRow++, budget.Code, usage.OrderNo, usage.Date, usage.Customer,
                    usage.ProgramCode + " · " + usage.ProgramDescription, usage.Cost, OrderStatus(usage.Status));
        }

        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return new RemoteStreamContent(stream, template ? "mau-ngan-sach-khuyen-mai.xlsx" : "ngan-sach-khuyen-mai.xlsx", Mime);

        void AddOptions(int column, string field, IEnumerable<(string Code, string Name)> values)
        {
            WriteRow(catalog, 3, L("CatalogCode"));
            catalog.Cell(2, column).Value = Header(field);
            catalog.Cell(2, column + 1).Value = Header("Description");
            catalog.Column(column).Width = 22;
            catalog.Column(column + 1).Width = 34;
            var row = 4;
            foreach (var (code, name) in values)
            {
                catalog.Cell(row, column).Value = code;
                catalog.Cell(row++, column + 1).Value = name;
            }
        }

        void AddDropdown(IXLWorksheet sheet, int column, string name, int catalogColumn, int count)
        {
            book.DefinedNames.Add(name, catalog.Range(4, catalogColumn, 3 + count, catalogColumn));
            sheet.Range(4, column, 503, column).CreateDataValidation().List("=" + name, inCellDropdown: true);
        }
    }

    public List<(int Row, SavePromotionBudgetDto Input)> Read(Stream stream, WorkbookRead result)
    {
        XLWorkbook workbook;
        try { workbook = OpenWorkbook(stream); }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or AccessViolationException))
        {
            AddIssue(result, Budgets, null, null, "InvalidWorkbook");
            return [];
        }

        using (workbook)
        {
            var budgetSheet = ReadSheet(workbook, Budgets, result);
            var allocationSheet = ReadSheet(workbook, Allocations, result);
            if (budgetSheet is null || allocationSheet is null || result.ErrorCount > 0)
                return [];

            var drafts = new Dictionary<string, (int Row, SavePromotionBudgetDto Input)>(StringComparer.OrdinalIgnoreCase);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in Rows(budgetSheet, Budgets).Take(201))
            {
                if (++result.ProgramCount > 200)
                {
                    AddIssue(result, Budgets, r.Index, "BudgetCode", "BudgetTooMany");
                    return [];
                }
                Process(r, () =>
                {
                    var code = r.Required("BudgetCode");
                    if (!declared.Add(code))
                        throw new WorkbookCellError("BudgetCode", "Duplicate");
                    drafts.Add(code, (r.Index, new()
                    {
                        Code = code, Description = r.Required("Description"), AllocateTo = r.Enum<BudgetAllocationTarget>("BudgetTarget"),
                        ApplyFor = r.Enum<BudgetUnit>("BudgetUnit"), FromDate = RequiredDate(r, "From"), ToDate = RequiredDate(r, "To"),
                        Total = RequiredAmount(r, "BudgetTotal")
                    }));
                });
            }
            if (result.ProgramCount == 0)
                AddIssue(result, Budgets, 4, "BudgetCode", "BudgetEmpty");

            var companies = targets.Companies.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
            var salespeople = targets.Salespeople.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
            var seenTargets = new HashSet<(int Row, Guid Id)>();
            foreach (var r in Rows(allocationSheet, Allocations))
                Process(r, () =>
                {
                    var code = r.Required("Budget");
                    if (!declared.Contains(code))
                        AddIssue(result, Allocations, r.Index, "Budget", "Reference");
                    var targetCode = r.Required("BudgetTargetCode");
                    var amount = RequiredAmount(r, "BudgetAllocated");
                    if (amount < 0 || !PromotionManager.Fits(amount, 4))
                        throw new WorkbookCellError("BudgetAllocated", "BudgetInvalidAmount");
                    if (!drafts.TryGetValue(code, out var draft))
                        return;
                    var lookup = draft.Input.AllocateTo == BudgetAllocationTarget.Company ? companies : salespeople;
                    if (!lookup.TryGetValue(targetCode, out var target) || target.Id is not { } targetId)
                        throw new WorkbookCellError("BudgetTargetCode", "Reference");
                    if (!seenTargets.Add((draft.Row, targetId)))
                        throw new WorkbookCellError("BudgetTargetCode", "Duplicate");
                    draft.Input.Allocations.Add(new() { TargetId = targetId, Amount = amount });
                });
            return drafts.Values.ToList();
        }

        void Process(ReadRow row, Action action)
        {
            try { action(); }
            catch (WorkbookCellError error) { AddIssue(result, row.Layout, row.Index, error.Field, error.Key); }
        }
    }

    public void BusinessIssue(WorkbookRead result, int row, string? field, string message) =>
        result.Add(new(L("Sheet:Budgets"), row, field is null ? null : Header(field), message));

    public void FileIssue(WorkbookRead result, string error) => AddIssue(result, Budgets, null, null, error);

    private IXLWorksheet AddSheet(XLWorkbook book, Layout layout, params string[] extras)
    {
        var fields = layout.Fields.Concat(extras).ToArray();
        var sheet = book.AddWorksheet(L("Sheet:" + layout.Name));
        Decorate(sheet, fields.Length);
        for (var i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            sheet.Cell(2, i + 1).Value = Header(field);
            sheet.Cell(3, i + 1).Value = L(i >= layout.Fields.Length || layout == History ? "BudgetReadOnly" : "BudgetHint:" + field);
            var column = sheet.Column(i + 1);
            column.Width = field is "Description" or "BudgetCustomer" or "BudgetProgram" ? 40 : 23;
            if (field is "BudgetCode" or "Budget" or "BudgetTargetCode")
                column.Style.NumberFormat.Format = "@";
        }
        return sheet;
    }

    private IXLWorksheet? ReadSheet(XLWorkbook book, Layout layout, WorkbookRead result)
    {
        if (!book.TryGetWorksheet(L("Sheet:" + layout.Name), out var sheet))
        {
            AddIssue(result, layout, null, null, "MissingSheet");
            return null;
        }
        for (var i = 0; i < layout.Fields.Length; i++)
        {
            var cell = sheet.Cell(2, i + 1);
            var field = layout.Fields[i];
            if (cell.HasFormula || cell.GetString().Trim() != Header(field))
                AddIssue(result, layout, 2, field, "InvalidHeader");
        }
        return sheet;
    }

    private static IEnumerable<ReadRow> Rows(IXLWorksheet sheet, Layout layout) => sheet.RowsUsed(XLCellsUsedOptions.Contents)
        .Where(r => r.RowNumber() >= 4 && r.Cells(1, layout.Fields.Length).Any(c => !c.IsEmpty(XLCellsUsedOptions.Contents)))
        .Select(r => new ReadRow(layout, r));

    private void AddIssue(WorkbookRead result, Layout layout, int? row, string? field, string key) =>
        result.Add(new(L("Sheet:" + layout.Name), row, field is null ? null : Header(field), L(key)));
    private static decimal RequiredAmount(ReadRow row, string field) =>
        row.Decimal(field) ?? throw new WorkbookCellError(field, "Required");
    private static DateOnly RequiredDate(ReadRow row, string field) =>
        row.Date(field) ?? throw new WorkbookCellError(field, "Required");
    private string L(string key) => localizer["Excel:" + key];
    private string Header(string key) => L("Field:" + key);
    private string EnumLabel<T>(T value) where T : struct, Enum => localizer[$"Enum:{typeof(T).Name}.{value}"];
    private string OrderStatus(SalesOrderStatus status) =>
        status == SalesOrderStatus.Cancelled ? localizer["BudgetUI:Refunded"] : EnumLabel(status);
}
