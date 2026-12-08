using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.Content;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT4Excel : AbpDemoTestBase<TcT4SerializableTestModule>
{
    private const string BudgetSheet = "Ngân sách";
    private const string AllocationSheet = "Phân bổ";
    private const string HistorySheet = "Lịch sử sử dụng";
    private const string SampleCode = "T4-XL-OK";
    private const string InvalidNumber = "Nhập số không có dấu phân nhóm. Nếu nhập chữ, dùng dấu chấm cho phần thập phân.";
    private const string DuplicateInFile = "Giá trị này xuất hiện nhiều lần trong tệp.";
    private const string DuplicateInDatabase = "Mã ngân sách đã tồn tại.";
    private const string InvalidReference = "Mã tham chiếu không có trong danh mục hoặc dữ liệu của tệp.";
    private const int FiveMiB = 5 * 1024 * 1024;
    private static readonly DateOnly From = new(2026, 12, 15);
    private static readonly DateOnly To = new(2026, 12, 31);

    private IPromotionBudgetAppService Budgets => GetRequiredService<IPromotionBudgetAppService>();
    private IPromotionBudgetExcelAppService Excel => GetRequiredService<IPromotionBudgetExcelAppService>();
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();

    [Fact]
    public async Task T4_088_Export_uses_both_search_and_completed_status()
    {
        await CreateBudgetAsync("T4-XLS-OPEN");
        var done = await CreateBudgetAsync("T4-XLS-DONE");
        await Budgets.CompleteAsync(done.Budget.Id, new(done.ConcurrencyStamp));

        using var file = await Excel.ExportAsync(new() { Search = "T4-XLS", Status = BudgetStatus.Completed });
        using var exported = new XLWorkbook(file.GetStream());

        Assert.Equal("T4-XLS-DONE", Assert.Single(DataKeys(exported, BudgetSheet)));
    }

    [Fact]
    public async Task T4_089_Export_details_only_include_the_selected_budget()
    {
        var (selected, _) = await ConfirmBudgetOrderAsync(code: "T4-XLS-01");
        await ConfirmBudgetOrderAsync(code: "T4-XLS-02");

        using var file = await Excel.ExportAsync(new(), selected.Budget.Id);
        using var exported = new XLWorkbook(file.GetStream());

        Assert.Equal("T4-XLS-01", Assert.Single(DataKeys(exported, BudgetSheet)));
        Assert.Equal("T4-XLS-01", Assert.Single(DataKeys(exported, AllocationSheet)));
        Assert.Equal("T4-XLS-01", Assert.Single(DataKeys(exported, HistorySheet)));
    }

    [Fact]
    public async Task T4_090_Export_keeps_refunded_history_and_actual_allocation_balances()
    {
        var (budget, order) = await ConfirmBudgetOrderAsync(includeSecondCompany: true);
        await Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp);

        using var file = await Excel.ExportAsync(new(), budget.Budget.Id);
        using var exported = new XLWorkbook(file.GetStream());

        var allocations = DataRows(exported, AllocationSheet).ToArray();
        Assert.Equal(2, allocations.Length);
        var npp1 = Assert.Single(allocations, x => x.Cell(2).GetString() == "NPP1");
        Assert.Equal(100_000d, npp1.Cell(3).GetDouble());
        Assert.Equal(0d, npp1.Cell(4).GetDouble());
        Assert.Equal(100_000d, npp1.Cell(5).GetDouble());
        Assert.Contains(allocations, x => x.Cell(2).GetString() == "NPP2" && x.Cell(3).GetDouble() == 0);

        var history = Assert.Single(DataRows(exported, HistorySheet));
        Assert.Equal(order.Header.OrderNo, history.Cell(2).GetString());
        Assert.Equal("Tạp hóa An Phú", history.Cell(4).GetString());
        Assert.Equal("TET27-VANG · Tết 2027 · Ưu đãi đơn hàng khách hạng Vàng", history.Cell(5).GetString());
        Assert.Equal(30_000d, history.Cell(6).GetDouble());
        Assert.Contains("Đã hoàn", history.Cell(7).GetString());
    }

    [Fact]
    public async Task T4_092_One_overallocated_budget_rejects_the_entire_import()
    {
        using var book = await NewWorkbookAsync(filled: false);
        FillBudget(book, 4, "T4-GOOD");
        FillBudget(book, 5, "T4-BAD");
        FillAllocation(book, 4, "T4-GOOD", 50);
        FillAllocation(book, 5, "T4-BAD", 101);
        var before = await AllocationCountAsync();

        var result = await ImportAsync(book);

        AssertIssue(result, book, BudgetSheet, 5, 7, "Tổng phân bổ không được vượt tổng ngân sách.");
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "T4-GOOD" })).Items);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "T4-BAD" })).Items);
        Assert.Equal(before, await AllocationCountAsync());
    }

    [Fact]
    public async Task T4_093_Importing_an_export_under_a_new_code_copies_only_configuration()
    {
        var (budget, _) = await ConfirmBudgetOrderAsync();
        var source = await Budgets.GetAsync(budget.Budget.Id);
        Assert.Single(source.History);
        Assert.Equal(30_000m, source.Budget.Used);
        using var file = await Excel.ExportAsync(new(), source.Budget.Id);
        using var book = new XLWorkbook(file.GetStream());
        book.Worksheet(BudgetSheet).Cell("A4").Value = "T4-COPY";
        book.Worksheet(AllocationSheet).Cell("A4").Value = "T4-COPY";

        await CheckAndImportAsync(book, count: 1);
        var copy = await ReadBudgetAsync("T4-COPY");

        Assert.Equal(BudgetStatus.Open, copy.Budget.Status);
        Assert.Equal(source.Budget.Description, copy.Budget.Description);
        Assert.Equal(source.Budget.ApplyFor, copy.Budget.ApplyFor);
        Assert.Equal(source.Budget.AllocateTo, copy.Budget.AllocateTo);
        Assert.Equal(source.Budget.FromDate, copy.Budget.FromDate);
        Assert.Equal(source.Budget.ToDate, copy.Budget.ToDate);
        Assert.Equal(source.Budget.Total, copy.Budget.Total);
        Assert.Equal(100_000m, copy.Budget.Allocated);
        Assert.Equal(0m, copy.Budget.Used);
        Assert.Equal(100_000m, copy.Budget.Remaining);
        var copiedAllocation = Assert.Single(copy.Allocations);
        Assert.Equal("NPP1", copiedAllocation.Code);
        Assert.Equal(100_000m, copiedAllocation.Amount);
        Assert.Equal(0m, copiedAllocation.Used);
        Assert.Empty(copy.History);
    }

    [Fact]
    public async Task T4_094_Duplicate_workbook_code_is_reported_at_the_second_code_cell()
    {
        using var book = await NewWorkbookAsync(filled: false);
        FillBudget(book, 4, "T4-LAP");
        FillBudget(book, 5, "t4-lap");
        FillAllocation(book, 4, "T4-LAP", 50);

        AssertIssue(await CheckAsync(book), book, BudgetSheet, 5, 1, DuplicateInFile);
    }

    [Fact]
    public async Task Budget_code_column_is_called_budget_code_in_the_template_and_in_import_errors()
    {
        using var book = await NewWorkbookAsync(filled: false);
        Assert.Equal(("Mã ngân sách", "Mã duy nhất, tối đa 32 ký tự"),
            (book.Worksheet(BudgetSheet).Cell(2, 1).GetString(), book.Worksheet(BudgetSheet).Cell(3, 1).GetString()));
        FillBudget(book, 4, "T4-COT");
        FillBudget(book, 5, "t4-cot");
        FillAllocation(book, 4, "T4-COT", 50);

        var result = await CheckAsync(book);

        Assert.Contains(new PromotionExcelErrorDto(BudgetSheet, 5, "Mã ngân sách", DuplicateInFile), result.Errors);
        Assert.DoesNotContain(result.Errors, x => x.Column == "Mã chương trình");
    }

    [Fact]
    public async Task T4_095_Existing_budget_code_rejects_import_and_preserves_description()
    {
        await CreateBudgetAsync("T4-DA-CO", "Gốc");
        using var book = await NewWorkbookAsync(filled: false);
        FillBudget(book, 4, "T4-DA-CO", "Mới");

        var result = await ImportAsync(book);

        AssertIssue(result, book, BudgetSheet, 4, 1, DuplicateInDatabase);
        Assert.Equal(0, result.ImportedCount);
        Assert.Equal("Gốc", (await ReadBudgetAsync("T4-DA-CO")).Budget.Description);
    }

    [Fact]
    public async Task T4_096_Allocation_to_an_undeclared_budget_reports_the_reference_cell()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(AllocationSheet).Cell("A4").Value = "T4-VANG";

        AssertIssue(await CheckAsync(book), book, AllocationSheet, 4, 1, InvalidReference);
    }

    [Fact]
    public async Task T4_097_An_invalid_parent_row_does_not_create_a_false_missing_reference()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(BudgetSheet).Cell("G4").Value = "1.000.000";
        book.Worksheet(AllocationSheet).Cell("C4").Value = "1.000.000";

        var result = await CheckAsync(book);

        AssertIssue(result, book, BudgetSheet, 4, 7, InvalidNumber);
        AssertIssue(result, book, AllocationSheet, 4, 3, InvalidNumber);
        Assert.DoesNotContain(result.Errors, x => x.Sheet == AllocationSheet && x.Row == 4 && x.Column == "Mã ngân sách");
    }

    [Fact]
    public async Task T4_098_Duplicate_allocation_target_points_to_the_second_target_cell()
    {
        using var book = await NewWorkbookAsync();
        FillAllocation(book, 5, SampleCode, 25);

        AssertIssue(await CheckAsync(book), book, AllocationSheet, 5, 2, DuplicateInFile);
    }

    [Fact]
    public async Task T4_099_Salesperson_code_is_invalid_in_a_company_allocation()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(AllocationSheet).Cell("B4").Value = "NV01";

        AssertIssue(await CheckAsync(book), book, AllocationSheet, 4, 2, InvalidReference);
    }

    [Fact]
    public async Task T4_100_Excel_date_and_both_text_date_formats_are_persisted_identically()
    {
        using var book = await NewWorkbookAsync(filled: false);
        FillBudget(book, 4, "T4-NGAY-EXCEL");
        FillBudget(book, 5, "T4-NGAY-VI");
        FillBudget(book, 6, "T4-NGAY-ISO");
        FillAllocation(book, 4, "T4-NGAY-EXCEL", 50);
        book.Worksheet(BudgetSheet).Cell("E5").Value = "15/12/2026";
        book.Worksheet(BudgetSheet).Cell("E6").Value = "2026-12-15";

        AssertImported(await ImportAsync(book), count: 3);

        var budgets = (await Budgets.GetListAsync(new() { Search = "T4-NGAY-" })).Items;
        Assert.Equal(3, budgets.Count);
        Assert.All(budgets, x => Assert.Equal(From, x.FromDate));
    }

    [Fact]
    public async Task T4_101_Impossible_date_points_to_the_start_date_cell()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(BudgetSheet).Cell("E4").Value = "31/02/2026";

        AssertIssue(await CheckAsync(book), book, BudgetSheet, 4, 5, "Nhập ngày Excel, dd/MM/yyyy hoặc yyyy-MM-dd.");
    }

    [Fact]
    public async Task T4_102_Numeric_cell_with_a_grouped_display_imports_its_underlying_value()
    {
        using var book = await NewWorkbookAsync();
        var total = book.Worksheet(BudgetSheet).Cell("G4");
        total.Value = 1_000_000;
        total.Style.NumberFormat.Format = "#,##0";

        await CheckAndImportAsync(book, count: 1);

        Assert.Equal(1_000_000m, (await ReadBudgetAsync(SampleCode)).Budget.Total);
    }

    [Fact]
    public async Task T4_103_Grouped_text_number_reports_the_total_cell()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(BudgetSheet).Cell("G4").Value = "1.000.000";

        AssertIssue(await CheckAsync(book), book, BudgetSheet, 4, 7, InvalidNumber);
    }

    [Fact]
    public async Task T4_104_Absent_allocation_sheet_has_a_Vietnamese_error()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(AllocationSheet).Delete();

        var result = await CheckAsync(book);

        Assert.False(result.IsValid);
        Assert.Contains(new PromotionExcelErrorDto(AllocationSheet, null, null, "Thiếu sheet bắt buộc."), result.Errors);
    }

    [Fact]
    public async Task T4_106_Csv_is_rejected_and_cannot_create_a_budget()
    {
        var csv = Encoding.UTF8.GetBytes("Mã,Mô tả,Phân bổ theo,Đơn vị,Từ ngày,Đến ngày,Tổng\nT4-CSV,Quỹ thử,Company,Portion,15/12/2026,31/12/2026,100\n");
        using var checkFile = Payload(csv, "ngan-sach.csv");
        using var importFile = Payload(csv, "ngan-sach.csv");

        var check = await Excel.CheckImportAsync(new(checkFile));
        var import = await Excel.ImportAsync(new(importFile));

        var expected = new PromotionExcelErrorDto(BudgetSheet, null, null, "Chọn tệp Excel có đuôi .xlsx.");
        Assert.False(check.IsValid);
        Assert.Contains(expected, check.Errors);
        Assert.False(import.IsValid);
        Assert.Contains(expected, import.Errors);
        Assert.Equal(0, import.ImportedCount);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "T4-CSV" })).Items);
    }

    [Fact]
    public async Task T4_108_Exactly_five_MiB_of_valid_xlsx_is_accepted()
    {
        using var book = await NewWorkbookAsync();
        using var content = Payload(PadWorkbook(book, FiveMiB));

        AssertValid(await Excel.CheckImportAsync(new(content)), count: 1);
    }

    [Fact]
    public async Task T4_109_One_byte_above_five_MiB_is_rejected()
    {
        using var book = await NewWorkbookAsync();
        using var content = Payload(PadWorkbook(book, FiveMiB + 1));

        var result = await Excel.CheckImportAsync(new(content));

        Assert.False(result.IsValid);
        Assert.Equal(0, result.ImportedCount);
        Assert.Contains(new PromotionExcelErrorDto(BudgetSheet, null, null,
            "Tệp Excel phải có nội dung và dung lượng tối đa 5 MB."), result.Errors);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = SampleCode })).Items);
    }

    [Fact]
    public async Task T4_110_Exactly_200_budgets_are_imported_as_open()
    {
        using var book = await BookWithBudgetRowsAsync(200);

        await CheckAndImportAsync(book, count: 200);

        var stored = await Budgets.GetListAsync(new() { Search = "T4-", MaxResultCount = 200 });
        Assert.Equal(200, stored.TotalCount);
        Assert.Equal(Enumerable.Range(1, 200).Select(i => $"T4-{i:000}"), stored.Items.Select(x => x.Code));
        Assert.All(stored.Items, budget => Assert.Equal(BudgetStatus.Open, budget.Status));
    }

    [Fact]
    public async Task T4_111_Row_204_is_rejected_as_the_201st_budget()
    {
        using var book = await BookWithBudgetRowsAsync(201);

        var result = await CheckAsync(book);

        AssertIssue(result, book, BudgetSheet, 204, 1, "Mỗi tệp được nhập tối đa 200 ngân sách.");
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "T4-" })).Items);
    }

    [Fact]
    public async Task T4_113_New_duplicate_between_check_and_import_rejects_the_whole_batch()
    {
        using var book = await NewWorkbookAsync(filled: false);
        FillBudget(book, 4, "T4-X1");
        FillBudget(book, 5, "T4-X2");
        FillAllocation(book, 4, "T4-X1", 50);
        var bytes = Save(book);
        using var checkFile = Payload(bytes);
        AssertValid(await Excel.CheckImportAsync(new(checkFile)), count: 2);
        await CreateBudgetAsync("T4-X2", "Tạo sau kiểm tra");

        using var importFile = Payload(bytes);
        var result = await Excel.ImportAsync(new(importFile));

        AssertIssue(result, book, BudgetSheet, 5, 1, DuplicateInDatabase);
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "T4-X1" })).Items);
        Assert.Equal("Tạo sau kiểm tra", (await ReadBudgetAsync("T4-X2")).Budget.Description);
    }

    [Fact]
    public async Task T4_117_Text_decimal_with_one_dot_persists_exactly()
    {
        using var book = await NewWorkbookAsync();
        book.Worksheet(AllocationSheet).Cell("C4").Value = "1.25";

        AssertImported(await ImportAsync(book), count: 1);

        var allocation = Assert.Single((await ReadBudgetAsync(SampleCode)).Allocations);
        Assert.Equal("NPP1", allocation.Code);
        Assert.Equal(1.25m, allocation.Amount);
    }

    [Fact]
    public async Task T4_118_Concurrent_imports_persist_one_budget_and_one_allocation()
    {
        using var book = await NewWorkbookAsync();
        var bytes = Save(book);
        var allocationCountBefore = await AllocationCountAsync();
        using var firstScope = ServiceProvider.CreateScope();
        using var secondScope = ServiceProvider.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IPromotionBudgetExcelAppService>();
        var second = secondScope.ServiceProvider.GetRequiredService<IPromotionBudgetExcelAppService>();
        using var firstCheck = Payload(bytes);
        using var secondCheck = Payload(bytes);
        AssertValid(await first.CheckImportAsync(new(firstCheck)), count: 1);
        AssertValid(await second.CheckImportAsync(new(secondCheck)), count: 1);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstImport = ImportOnStartAsync(first);
        var secondImport = ImportOnStartAsync(second);
        start.SetResult();
        var results = await Task.WhenAll(firstImport, secondImport);

        Assert.Equal(1, results.Sum(x => x.ImportedCount));
        AssertImported(Assert.Single(results, x => x.ImportedCount == 1), count: 1);
        var listed = await Budgets.GetListAsync(new() { Search = SampleCode });
        Assert.Equal(1, listed.TotalCount);
        var budget = Assert.Single(listed.Items);
        Assert.Equal(SampleCode, budget.Code);
        var allocation = Assert.Single((await Budgets.GetAsync(budget.Id)).Allocations);
        Assert.Equal("NPP1", allocation.Code);
        Assert.Equal(50m, allocation.Amount);
        Assert.Equal(allocationCountBefore + 1, await AllocationCountAsync());

        async Task<PromotionExcelResultDto> ImportOnStartAsync(IPromotionBudgetExcelAppService session)
        {
            using var file = Payload(bytes);
            await start.Task.ConfigureAwait(false);
            return await session.ImportAsync(new(file));
        }
    }

    private async Task<(PromotionBudgetDetailDto Budget, SalesOrderDetailDto Order)> ConfirmBudgetOrderAsync(
        bool includeSecondCompany = false, string code = "T4-TIEN")
    {
        var budget = await CreateBudgetAsync(code, allocation: 100_000, unit: BudgetUnit.Amount,
            total: 100_000, includeSecondCompany: includeSecondCompany);
        await Budgets.CompleteAsync(budget.Budget.Id, new(budget.ConcurrencyStamp));
        await WithUnitOfWorkAsync(async () =>
        {
            var programs = GetRequiredService<IRepository<PromotionProgram, Guid>>();
            var program = await programs.GetAsync(x => x.Code == "TET27-VANG");
            var tiers = GetRequiredService<IRepository<PromotionBreak, Guid>>();
            var tier = await tiers.GetAsync(x => x.PromotionProgramId == program.Id && x.BreakValue == 350_000);
            tier.PromotionBudgetId = budget.Budget.Id;
            await tiers.UpdateAsync(tier);
        });
        var lookups = GetRequiredService<IPromotionLookupAppService>();
        var customer = Assert.Single(await lookups.GetCustomersAsync("KH001"));
        var product = Assert.Single(await lookups.GetProductsAsync("SP015"));
        var unit = Assert.Single(await lookups.GetUnitsAsync(product.Id), x => x.Code == "HOP");
        var order = await Orders.CreateAsync(new()
        {
            CustomerId = customer.Id!.Value,
            OrderDate = From,
            Lines = [new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = 1, UnitPrice = 400_000 }]
        });
        Assert.Equal(SalesOrderStatus.Confirmed, order.Header.Status);
        var charge = Assert.Single(order.Discounts, x => x.PromotionBudgetId == budget.Budget.Id);
        Assert.Equal(30_000m, charge.BudgetCost);
        Assert.Equal(70_000m, (await Budgets.GetAsync(budget.Budget.Id)).Budget.Remaining);
        return (budget, order);
    }

    private async Task<PromotionBudgetDetailDto> CreateBudgetAsync(string code, string description = "Quỹ thử",
        decimal? allocation = null, BudgetUnit unit = BudgetUnit.Portion, decimal total = 100,
        bool includeSecondCompany = false)
    {
        var input = new SavePromotionBudgetDto
        {
            Code = code, Description = description, FromDate = From, ToDate = To, Total = total,
            AllocateTo = BudgetAllocationTarget.Company, ApplyFor = unit
        };
        if (allocation is { } amount)
        {
            var companies = (await Budgets.GetTargetsAsync()).Companies;
            input.Allocations.Add(new() { TargetId = Assert.Single(companies, x => x.Code == "NPP1").Id!.Value, Amount = amount });
            if (includeSecondCompany)
                input.Allocations.Add(new() { TargetId = Assert.Single(companies, x => x.Code == "NPP2").Id!.Value, Amount = 0 });
        }
        return await Budgets.CreateAsync(input);
    }

    private async Task<PromotionBudgetDetailDto> ReadBudgetAsync(string code)
    {
        var item = Assert.Single((await Budgets.GetListAsync(new() { Search = code })).Items, x => x.Code == code);
        return await Budgets.GetAsync(item.Id);
    }

    private Task<long> AllocationCountAsync() => WithUnitOfWorkAsync(() =>
        GetRequiredService<IRepository<PromotionBudgetAllocation, Guid>>().GetCountAsync());

    private async Task<XLWorkbook> NewWorkbookAsync(bool filled = true)
    {
        using var template = await Excel.GetTemplateAsync();
        // ClosedXML rereads its source when saving. Keep a managed copy for the workbook's lifetime.
        var source = new MemoryStream();
        await template.GetStream().CopyToAsync(source);
        source.Position = 0;
        var book = new XLWorkbook(source);
        if (filled)
        {
            FillBudget(book, 4, SampleCode);
            FillAllocation(book, 4, SampleCode, 50);
        }
        return book;
    }

    private async Task<XLWorkbook> BookWithBudgetRowsAsync(int count)
    {
        var book = await NewWorkbookAsync(filled: false);
        for (var i = 1; i <= count; i++)
            FillBudget(book, 3 + i, $"T4-{i:000}");
        FillAllocation(book, 4, "T4-001", 50);
        return book;
    }

    private static void FillBudget(XLWorkbook book, int row, string code, string description = "Quỹ thử")
    {
        var cells = book.Worksheet(BudgetSheet).Row(row);
        cells.Cell(1).Value = code;
        cells.Cell(2).Value = description;
        cells.Cell(3).Value = "Company";
        cells.Cell(4).Value = "Portion";
        cells.Cell(5).Value = From.ToDateTime(TimeOnly.MinValue);
        cells.Cell(6).Value = To.ToDateTime(TimeOnly.MinValue);
        cells.Cell(7).Value = 100;
    }

    private static void FillAllocation(XLWorkbook book, int row, string code, double amount)
    {
        var cells = book.Worksheet(AllocationSheet).Row(row);
        cells.Cell(1).Value = code;
        cells.Cell(2).Value = "NPP1";
        cells.Cell(3).Value = amount;
    }

    private async Task<PromotionExcelResultDto> CheckAsync(XLWorkbook book)
    {
        using var file = Payload(Save(book));
        return await Excel.CheckImportAsync(new(file));
    }

    private async Task<PromotionExcelResultDto> ImportAsync(XLWorkbook book)
    {
        using var file = Payload(Save(book));
        return await Excel.ImportAsync(new(file));
    }

    private async Task CheckAndImportAsync(XLWorkbook book, int count)
    {
        var bytes = Save(book);
        using var check = Payload(bytes);
        AssertValid(await Excel.CheckImportAsync(new(check)), count);
        using var import = Payload(bytes);
        AssertImported(await Excel.ImportAsync(new(import)), count);
    }

    private static IEnumerable<IXLRow> DataRows(XLWorkbook book, string sheet) => book.Worksheet(sheet)
        .RowsUsed(XLCellsUsedOptions.Contents).Where(x => x.RowNumber() >= 4 && !x.Cell(1).IsEmpty());

    private static IEnumerable<string> DataKeys(XLWorkbook book, string sheet) =>
        DataRows(book, sheet).Select(x => x.Cell(1).GetString());

    private static void AssertIssue(PromotionExcelResultDto result, XLWorkbook book, string sheet, int row,
        int column, string message)
    {
        var header = book.Worksheet(sheet).Cell(2, column).GetString();
        Assert.False(result.IsValid);
        Assert.Contains(new PromotionExcelErrorDto(sheet, row, header, message), result.Errors);
    }

    private static void AssertValid(PromotionExcelResultDto result, int count)
    {
        Assert.Empty(result.Errors);
        Assert.True(result.IsValid);
        Assert.Equal(count, result.ProgramCount);
    }

    private static void AssertImported(PromotionExcelResultDto result, int count)
    {
        AssertValid(result, count);
        Assert.Equal(count, result.ImportedCount);
    }

    private static byte[] Save(XLWorkbook book)
    {
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static RemoteStreamContent Payload(byte[] bytes, string name = "ngan-sach.xlsx") =>
        new(new MemoryStream(bytes, writable: false), name);

    private static byte[] PadWorkbook(XLWorkbook book, int length)
    {
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var contentTypes = zip.GetEntry("[Content_Types].xml")!;
            using var manifestStream = contentTypes.Open();
            var manifest = XDocument.Load(manifestStream);
            var root = manifest.Root!;
            root.Add(new XElement(root.Name.Namespace + "Default",
                new XAttribute("Extension", "bin"), new XAttribute("ContentType", "application/octet-stream")));
            manifestStream.SetLength(0);
            manifestStream.Position = 0;
            manifest.Save(manifestStream);
            zip.CreateEntry("padding.bin", CompressionLevel.NoCompression);
        }
        var paddingSize = checked(length - (int)stream.Length);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        using (var padding = zip.GetEntry("padding.bin")!.Open())
            padding.Write(new byte[paddingSize]);
        Assert.Equal(length, stream.Length);
        return stream.ToArray();
    }
}
