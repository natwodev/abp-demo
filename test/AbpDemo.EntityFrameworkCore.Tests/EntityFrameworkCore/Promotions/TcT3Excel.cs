using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Volo.Abp;
using Volo.Abp.Content;
using Volo.Abp.EntityFrameworkCore;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    private const string ProgramSheet = "Chương trình";
    private const string TierSheet = "Mức";
    private const string RuleSheet = "Điều kiện";

    [Theory]
    [InlineData("T3-100", 499, 499)]
    [InlineData("T3-101", 500, 500)]
    [InlineData("T3-102", 501, 500)]
    public async Task T3_Export_respects_filter_and_500_program_limit(string tc, int seeded, int expected)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await WithUnitOfWorkAsync(async () =>
        {
            var programs = Enumerable.Range(1, seeded).Select(i => new PromotionProgram(Guid.NewGuid())
            {
                Code = $"{tc}-{i:D3}", Description = "Chương trình thử T3", FromDate = TestDate, ApplyFor = "C"
            }).ToList();
            await Repository<PromotionProgram>().InsertManyAsync(programs);
            await Repository<PromotionBreak>().InsertManyAsync(programs.Select(p => new PromotionBreak(Guid.NewGuid())
            {
                PromotionProgramId = p.Id, Idx = 1, Description = "Mức thử", BreakValue = 350_000, Discount = 30_000
            }));
        });

        using var export = await Excel.ExportAsync(new() { Search = tc + "-" });
        using var book = new XLWorkbook(export.GetStream());
        var codes = ProgramCodes(book);
        Assert.Equal(expected, codes.Length);
        Assert.Equal(expected, codes.Distinct().Count());
        Assert.All(codes, code => Assert.StartsWith(tc + "-", code));
    }

    [Fact]
    public async Task T3_109_Imported_explanation_is_derived_from_the_saved_program()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("T3-109");
        book.Worksheet(ProgramSheet).Cell("W4").Value = "Tặng 99 Chai";
        await ImportValidAsync(book, 1);

        var saved = await FindProgramAsync("T3-109");
        Assert.Equal(PromotionStatus.Open, saved.Status);
        var text = await ExplainAsync(saved);
        Assert.Contains("350.000 ₫", text);
        Assert.Contains("30.000 ₫", text);
        Assert.DoesNotContain("Tặng 99 Chai", text);
    }

    [Theory]
    [InlineData("T3-114", 100, 101, "Giảm", "100")]
    [InlineData("T3-115", 0, 30_000, "Giá trị mức", "lớn hơn 0")]
    [InlineData("T3-116", -1, 30_000, "Giá trị mức", "lớn hơn 0")]
    public async Task T3_Invalid_tier_is_rejected_with_an_actionable_cell_error(
        string tc, int threshold, int discount, string column, string message)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync(tc);
        var draft = Draft(tc);
        draft.Breaks[0].BreakValue = threshold;
        draft.Breaks[0].Discount = discount;
        if (tc == "T3-114")
        {
            draft.PromoBy = PromoBy.P;
            book.Worksheet(ProgramSheet).Cell("F4").Value = "P";
        }
        book.Worksheet(TierSheet).Cell("D4").Value = threshold;
        book.Worksheet(TierSheet).Cell("E4").Value = discount;
        var builder = await Assert.ThrowsAsync<BusinessException>(() => Programs.CreateAsync(draft));
        Assert.Equal(PromotionErrorCodes.PromotionBreakInvalid, builder.Code);

        var result = await ImportAsync(book);
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Programs.GetListAsync(new() { Search = tc })).Items);
        AssertWorkbookIssue(result, TierSheet, 4, column, message);
    }

    [Fact]
    public async Task T3_117_Import_retains_all_32_code_characters()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var code = new string('A', 32);
        using var book = await TemplateAsync(code);
        await ImportValidAsync(book, 1);
        var saved = await FindProgramAsync(code);
        Assert.Equal((code, PromotionStatus.Open), (saved.Code, saved.Status));
    }

    [Fact]
    public async Task T3_118_Import_rejects_33_character_code_at_the_code_cell()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var code = new string('A', 33);
        using var book = await TemplateAsync(code);
        var result = await ImportAsync(book);
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Programs.GetListAsync(new() { Search = code[..32] })).Items);
        AssertWorkbookIssue(result, ProgramSheet, 4, "Mã chương trình", "32");
    }

    [Fact]
    public async Task T1_082_Checking_a_workbook_without_conditions_warns_but_stays_valid()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("KHONG-DIEU-KIEN");

        var result = await CheckWorkbookAsync(WorkbookBytes(book));

        Assert.True(result.IsValid, FormatIssues(result));
        var warning = Assert.Single(result.Warnings);
        Assert.Equal((ProgramSheet, (int?)4, "Mã chương trình"), (warning.Sheet, warning.Row, warning.Column));
        Assert.Contains("KHONG-DIEU-KIEN chưa có điều kiện, sẽ áp cho mọi đơn", warning.Message);
    }

    [Fact]
    public async Task T3_121_Normalized_duplicate_codes_in_one_workbook_are_rejected()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("T3-DUP");
        WriteWorkbookRow(book, 5, "SECOND", " t3-dup ");
        var result = await ImportAsync(book);
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Programs.GetListAsync(new() { Search = "T3-DUP" })).Items);
        AssertWorkbookIssue(result, ProgramSheet, 5, "Mã chương trình", "xuất hiện nhiều lần");
    }

    [Fact]
    public async Task T3_132_Missing_rules_sheet_is_reported_in_Vietnamese()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("T3-132");
        book.Worksheet(RuleSheet).Delete();
        var result = await CheckWorkbookAsync(WorkbookBytes(book));
        Assert.Equal(0, result.ProgramCount);
        AssertWorkbookIssue(result, RuleSheet, null, null, "Thiếu sheet");
    }

    [Fact]
    public async Task T3_133_Changed_header_is_reported_at_row_two()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("T3-133");
        book.Worksheet(ProgramSheet).Cell("B2").Value = "Mã sai";
        var result = await CheckWorkbookAsync(WorkbookBytes(book));
        AssertWorkbookIssue(result, ProgramSheet, 2, "Mã chương trình", "Tên cột không khớp");
    }

    [Theory]
    [InlineData("T3-134", "cat-mat-cuoi.xlsx", "Tệp bị hỏng")]
    [InlineData("T3-135", "ket-qua.xls", "đuôi .xlsx")]
    [InlineData("T3-136", "van-ban.xlsx", "Tệp bị hỏng")]
    [InlineData("T3-137", "rong.xlsx", "phải có nội dung")]
    public async Task T3_Bad_upload_is_reported_and_next_workbook_still_validates(string tc, string filename, string message)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync(tc);
        var valid = WorkbookBytes(book);
        var invalid = tc switch
        {
            "T3-134" => valid[..^64],
            // BIFF2 worksheet: BOF, dimensions, one integer cell, EOF.
            "T3-135" => Convert.FromHexString("0900040002001000000008000000010000000100020009000000000000000001000A000000"),
            "T3-136" => Encoding.UTF8.GetBytes("Không phải bảng tính.\nChỉ là văn bản."),
            _ => Array.Empty<byte>()
        };
        var rejected = await CheckWorkbookAsync(invalid, filename);
        Assert.Equal(0, rejected.ProgramCount);
        Assert.Contains(message, Assert.Single(rejected.Errors).Message, StringComparison.OrdinalIgnoreCase);

        var recovered = await CheckWorkbookAsync(valid);
        Assert.True(recovered.IsValid, FormatIssues(recovered));
        Assert.Equal(1, recovered.ProgramCount);
    }

    [Theory]
    [InlineData("T3-138", 5_242_879, true)]
    [InlineData("T3-139", 5_242_880, true)]
    [InlineData("T3-140", 5_242_881, false)]
    public async Task T3_Workbook_size_boundary_uses_actual_bytes(string tc, int size, bool accepted)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync(tc);
        var bytes = PadWorkbook(WorkbookBytes(book), size);
        Assert.Equal(size, bytes.Length);
        using (var verification = new XLWorkbook(new MemoryStream(bytes)))
            Assert.Equal(tc, Assert.Single(ProgramCodes(verification)));

        var result = await CheckWorkbookAsync(bytes);
        if (accepted)
        {
            Assert.True(result.IsValid, FormatIssues(result));
            Assert.Equal(1, result.ProgramCount);
            Assert.Equal(0, result.ErrorCount);
        }
        else
        {
            Assert.Equal(0, result.ProgramCount);
            Assert.Contains("5 MB", Assert.Single(result.Errors).Message);
        }
    }

    [Theory]
    [InlineData("T3-141", 199, true)]
    [InlineData("T3-142", 200, true)]
    [InlineData("T3-143", 201, false)]
    public async Task T3_Import_program_count_boundary(string tc, int count, bool accepted)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync();
        for (var index = 1; index <= count; index++)
        {
            var code = $"{tc}-{index:D3}";
            WriteWorkbookRow(book, index + 3, code, code);
        }
        var payload = WorkbookBytes(book);
        Assert.True(payload.Length < 5_242_880);
        var result = await ImportAsync(payload);
        if (accepted)
        {
            Assert.True(result.IsValid, FormatIssues(result));
            Assert.Equal(count, result.ImportedCount);
            await WithUnitOfWorkAsync(async () =>
            {
                var saved = await Repository<PromotionProgram>().GetListAsync(p => p.Code.StartsWith(tc + "-"));
                Assert.Equal(Enumerable.Range(1, count).Select(i => $"{tc}-{i:D3}"), saved.Select(p => p.Code).Order());
                Assert.All(saved, p => Assert.Equal(PromotionStatus.Open, p.Status));
            });
        }
        else
        {
            Assert.Equal(0, result.ImportedCount);
            Assert.Empty((await Programs.GetListAsync(new() { Search = tc })).Items);
            AssertWorkbookIssue(result, ProgramSheet, 204, null, "200");
        }
    }

    [Fact]
    public async Task T3_146_An_invalid_second_row_leaves_no_program_tier_or_history()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("T3-146-A");
        WriteWorkbookRow(book, 5, "T3-146-B", "T3-146-B");
        book.Worksheet(TierSheet).Cell("D5").Value = -1;

        var before = await ImportCountsAsync();
        var result = await ImportAsync(book);
        Assert.Equal(0, result.ImportedCount);
        Assert.Empty((await Programs.GetListAsync(new() { Search = "T3-146-" })).Items);
        Assert.Equal(before, await ImportCountsAsync());
        AssertWorkbookIssue(result, TierSheet, 5, "Giá trị mức", "Mức");
    }

    [Fact]
    public async Task T3_147_Failed_second_detail_write_rolls_back_both_headers_and_details()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync("T3-147-A");
        WriteWorkbookRow(book, 5, "T3-147-B", "T3-147-B");

        var before = await ImportCountsAsync();
        await WithUnitOfWorkAsync(async () =>
        {
            var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER TcT3FailSecondTier
                BEFORE INSERT ON AppPromotionBreak
                WHEN EXISTS (SELECT 1 FROM AppPromotionProgram WHERE Id = NEW.PromotionProgramId AND Code = 'T3-147-B')
                     AND EXISTS (SELECT 1 FROM AppPromotionProgram WHERE Code = 'T3-147-A')
                BEGIN
                  SELECT RAISE(ABORT, 'T3 second tier write');
                END
                """);
        });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => ImportAsync(book));
        Assert.Contains("T3 second tier write", Assert.IsType<SqliteException>(error.InnerException).Message);
        Assert.Empty((await Programs.GetListAsync(new() { Search = "T3-147-" })).Items);
        Assert.Equal(before, await ImportCountsAsync());
    }

    [Theory]
    [InlineData("T3-151", null, true)]
    [InlineData("T3-152", "07/12/2026", true)]
    [InlineData("T3-153", "2026-12-07", true)]
    [InlineData("T3-154", "31/02/2026", false)]
    [InlineData("T3-155", "12/31/2026", false)]
    public async Task T3_Import_reads_supported_calendar_formats(string tc, string? text, bool valid)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync(tc);
        var cell = book.Worksheet(ProgramSheet).Cell("I4");
        cell.Value = text is null ? TestDate.ToDateTime(TimeOnly.MinValue) : text;
        var result = await ImportAsync(book);
        if (valid)
        {
            Assert.True(result.IsValid, FormatIssues(result));
            Assert.Equal(1, result.ImportedCount);
            Assert.Equal(TestDate, (await FindProgramAsync(tc)).FromDate);
        }
        else
        {
            Assert.Equal(0, result.ImportedCount);
            AssertWorkbookIssue(result, ProgramSheet, 4, "Từ ngày", "Nhập ngày Excel");
        }
    }

    [Theory]
    [InlineData("T3-156", null, true)]
    [InlineData("T3-157", "1500.5", true)]
    [InlineData("T3-158", "1,500", false)]
    [InlineData("T3-159", "1.000.000", false)]
    public async Task T3_Import_rejects_grouped_text_but_accepts_valid_decimal_cells(string tc, string? text, bool valid)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync(tc);
        var cell = book.Worksheet(TierSheet).Cell("D4");
        cell.Value = text is null ? 1500.5 : text;
        if (text is null)
            cell.Style.NumberFormat.Format = "#,##0.0";
        var result = await ImportAsync(book);
        if (valid)
        {
            Assert.True(result.IsValid, FormatIssues(result));
            Assert.Equal(1, result.ImportedCount);
            Assert.Equal(1500.5m, Assert.Single((await FindProgramAsync(tc)).Breaks).BreakValue);
        }
        else
        {
            Assert.Equal(0, result.ImportedCount);
            Assert.Empty((await Programs.GetListAsync(new() { Search = tc })).Items);
            AssertWorkbookIssue(result, TierSheet, 4, "Giá trị mức", "không có dấu phân nhóm");
        }
    }

    private async Task<XLWorkbook> TemplateAsync(string? code = null)
    {
        using var template = await Excel.GetTemplateAsync();
        var source = new MemoryStream();
        await template.GetStream().CopyToAsync(source);
        source.Position = 0;
        var book = new XLWorkbook(source);
        if (code is not null)
            WriteWorkbookRow(book, 4, code, code);
        return book;
    }

    private static void WriteWorkbookRow(XLWorkbook book, int row, string key, string code)
    {
        var program = book.Worksheet(ProgramSheet).Row(row);
        program.Cell(1).Value = key;
        program.Cell(2).Value = code;
        program.Cell(3).Value = "Chương trình thử T3";
        program.Cell(4).Value = "D";
        program.Cell(6).Value = "A";
        program.Cell(7).Value = "A";
        program.Cell(9).Value = "2026-12-07";

        var tier = book.Worksheet(TierSheet).Row(row);
        tier.Cell(1).Value = key;
        tier.Cell(2).Value = 1;
        tier.Cell(3).Value = "Mức thử";
        tier.Cell(4).Value = 350_000;
        tier.Cell(5).Value = 30_000;
    }

    private static byte[] WorkbookBytes(XLWorkbook book)
    {
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static RemoteStreamContent WorkbookFile(byte[] bytes, string filename = "T3.xlsx") =>
        new(new MemoryStream(bytes), filename);

    private async Task<PromotionExcelResultDto> CheckWorkbookAsync(byte[] bytes, string filename = "T3.xlsx")
    {
        using var file = WorkbookFile(bytes, filename);
        return await Excel.CheckImportAsync(new(file));
    }

    private Task<PromotionExcelResultDto> ImportAsync(XLWorkbook book) => ImportAsync(WorkbookBytes(book));

    private async Task<PromotionExcelResultDto> ImportAsync(byte[] bytes)
    {
        using var file = WorkbookFile(bytes);
        return await Excel.ImportAsync(new(file));
    }

    private async Task ImportValidAsync(XLWorkbook book, int expected)
    {
        var result = await ImportAsync(book);
        Assert.True(result.IsValid, FormatIssues(result));
        Assert.Equal(expected, result.ImportedCount);
    }

    private Task<(long Programs, long Tiers, long History)> ImportCountsAsync() => WithUnitOfWorkAsync(async () =>
        (await Repository<PromotionProgram>().GetCountAsync(), await Repository<PromotionBreak>().GetCountAsync(),
            await Repository<PromotionHistory>().GetCountAsync()));

    private static string[] ProgramCodes(XLWorkbook book) => book.Worksheet(ProgramSheet).RowsUsed()
        .Where(row => row.RowNumber() >= 4).Select(row => row.Cell(2).GetString()).Where(code => code != "").ToArray();

    private static void AssertWorkbookIssue(PromotionExcelResultDto result, string sheet, int? row, string? column, string message)
    {
        Assert.False(result.IsValid);
        Assert.True(result.Errors.Any(issue => issue.Sheet == sheet && issue.Row == row &&
            (column is null || issue.Column == column) &&
            issue.Message.Contains(message, StringComparison.OrdinalIgnoreCase)), FormatIssues(result));
    }

    private static string FormatIssues(PromotionExcelResultDto result) =>
        string.Join(" | ", result.Errors.Select(issue => $"{issue.Sheet}/{issue.Row}/{issue.Column}: {issue.Message}"));

    private static byte[] PadWorkbook(byte[] original, int targetSize)
    {
        var baseline = AddPadding(0);
        return AddPadding(targetSize - baseline.Length);

        byte[] AddPadding(int spaces)
        {
            using var stream = new MemoryStream();
            stream.Write(original);
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
            {
                using var entry = archive.CreateEntry("fixture-padding.xml", CompressionLevel.NoCompression).Open();
                entry.Write("<padding>"u8);
                entry.Write(Encoding.ASCII.GetBytes(new string(' ', spaces)));
                entry.Write("</padding>"u8);
            }
            return stream.ToArray();
        }
    }
}
