using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Localization;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using ClosedXML.Excel;
using Microsoft.Extensions.Localization;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.BlobStoring;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Localization;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

/// <summary>
/// T7: nút «Xoá» cho chương trình đã hủy và danh sách «CTKM bị loại» bỏ chương trình đã hủy / đã hết hạn.
/// Dùng chung khung của T3 (ngày cố định 07/12/2026, quyền thật, cấp duyệt mẫu).
/// </summary>
public partial class TcT3
{
    private const string Unapproved = "Chương trình chưa được duyệt.";

    private IPromotionBudgetAppService T7Budgets => GetRequiredService<IPromotionBudgetAppService>();
    private IPromotionBudgetExcelAppService T7BudgetExcel => GetRequiredService<IPromotionBudgetExcelAppService>();

    // ---- 1. «CTKM bị loại» ----

    [Fact]
    public async Task T7_001_Simulation_lists_only_programs_that_could_still_apply()
    {
        using var culture = CultureHelper.Use("vi");
        using var admin = Principal.Change(await GetPrincipalAsync());
        var input = await DrinkOrderAsync(40, 10_000);
        var baseline = await Orders.SimulateAsync(input);

        var cancelled = await MoveToAsync(await Programs.CreateAsync(Draft("T7-001-HUY")), PromotionStatus.Cancelled);
        var expired = await MoveToAsync(await Programs.CreateAsync(ExpiredDraft("T7-001-HET")), PromotionStatus.Completed);
        var expiredOpen = await Programs.CreateAsync(ExpiredDraft("T7-001-HET-MO"));
        var open = await Programs.CreateAsync(Draft("T7-001-MO"));
        var pending = await MoveToAsync(await Programs.CreateAsync(Draft("T7-001-CHO")), PromotionStatus.PendingApproval);
        var rejected = await MoveToAsync(await Programs.CreateAsync(Draft("T7-001-TC")), PromotionStatus.Rejected);
        var later = Draft("T7-001-SAU");
        later.FromDate = TestDate.AddDays(5);
        var notYet = await MoveToAsync(await Programs.CreateAsync(later), PromotionStatus.Completed);
        var big = Draft("T7-001-DAT");
        big.Breaks[0].BreakValue = 9_000_000;
        var shortfall = await MoveToAsync(await Programs.CreateAsync(big), PromotionStatus.Completed);

        var result = await Orders.SimulateAsync(input);

        var shown = result.Rejected.Select(x => x.ProgramId).ToList();
        Assert.Equal(shown.Distinct().Count(), shown.Count);
        foreach (var hidden in new[] { cancelled, expired, expiredOpen })
            Assert.DoesNotContain(hidden.Id, shown);
        Assert.DoesNotContain(result.Rejected, x => x.Code == "KM-HET-HAN");
        foreach (var unapproved in new[] { open, pending, rejected })
        {
            var row = Assert.Single(result.Rejected, x => x.ProgramId == unapproved.Id);
            Assert.Equal((PromotionReason.PromotionInactive, Unapproved), (row.Reason, row.Explanation));
        }
        Assert.Equal(PromotionReason.PromotionInactive, Assert.Single(result.Rejected, x => x.Code == "TET27-COMBO").Reason);
        Assert.Equal(PromotionReason.NotYetActive, Assert.Single(result.Rejected, x => x.ProgramId == notYet.Id).Reason);
        Assert.Equal(PromotionReason.AmountBelowBreakpoint, Assert.Single(result.Rejected, x => x.ProgramId == shortfall.Id).Reason);
        // Chỉ danh sách bị loại đổi: chương trình được áp và tiền giảm y như trước.
        Assert.Equal(Applied(baseline), Applied(result));
        Assert.Equal((baseline.DiscountTotal, baseline.NetTotal), (result.DiscountTotal, result.NetTotal));
    }

    [Fact]
    public async Task T7_002_Order_preview_and_confirmation_use_the_same_filtered_list()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var cancelled = await MoveToAsync(await Programs.CreateAsync(Draft("T7-002-HUY")), PromotionStatus.Cancelled);
        var expired = await MoveToAsync(await Programs.CreateAsync(ExpiredDraft("T7-002-HET")), PromotionStatus.Completed);
        var open = await Programs.CreateAsync(Draft("T7-002-MO"));
        var input = new SalesOrderPreviewInput { Order = await DrinkOrderAsync(40, 10_000) };

        var preview = await Orders.PreviewAsync(input);
        var listed = preview.Simulation.Rejected.Select(x => x.ProgramId).ToList();
        Assert.DoesNotContain(cancelled.Id, listed);
        Assert.DoesNotContain(expired.Id, listed);
        Assert.DoesNotContain(preview.Simulation.Rejected, x => x.Code == "KM-HET-HAN");
        Assert.Contains(open.Id, listed);

        // Mã xem lại tính trên cùng danh sách đã lọc nên bấm xác nhận một lần là xong, không bị bắt xem lại.
        var confirmed = await Orders.ConfirmOrderAsync(Guid.NewGuid(), new() { Preview = input, ReviewToken = preview.ReviewToken });
        Assert.Null(confirmed.Review);
        var order = Assert.IsType<SalesOrderDetailDto>(confirmed.Order);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Header.Status);
        Assert.Equal(listed, order.Rejected.Select(x => x.ProgramId));
        Assert.Equal(Applied(preview.Simulation), Applied(order.Applied));
        Assert.Equal(preview.Simulation.DiscountTotal, order.Header.DiscountTotal);
        var reopened = await Orders.GetAsync(order.Header.Id);
        Assert.Equal(listed, reopened.Rejected.Select(x => x.ProgramId));
    }

    [Fact]
    public async Task T7_003_Saved_order_stops_listing_programs_cancelled_or_deleted_later()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var big = Draft("T7-003-DAT");
        big.Breaks[0].BreakValue = 9_000_000;
        var shortfall = await MoveToAsync(await Programs.CreateAsync(big), PromotionStatus.Completed);
        var open = await Programs.CreateAsync(Draft("T7-003-MO"));
        var order = await Orders.CreateAsync(await DrinkOrderAsync(40, 10_000));
        var before = await Orders.GetAsync(order.Header.Id);
        Assert.Contains(before.Rejected, x => x.ProgramId == shortfall.Id);
        Assert.Contains(before.Rejected, x => x.ProgramId == open.Id);

        var cancelled = await Programs.CancelAsync(shortfall.Id, Version(shortfall));
        var afterCancel = await Orders.GetAsync(order.Header.Id);
        Assert.DoesNotContain(afterCancel.Rejected, x => x.ProgramId == shortfall.Id);
        Assert.Contains(afterCancel.Rejected, x => x.ProgramId == open.Id);

        await Programs.DeleteAsync(cancelled.Id, cancelled.ConcurrencyStamp!);
        await Programs.DeleteAsync(open.Id, open.ConcurrencyStamp!);
        var after = await Orders.GetAsync(order.Header.Id);
        Assert.DoesNotContain(after.Rejected, x => x.ProgramId == shortfall.Id || x.ProgramId == open.Id);
        Assert.Equal(before.Rejected.Count - 2, after.Rejected.Count);
        Assert.Equal(Applied(before.Applied), Applied(after.Applied));
        Assert.Equal(before.Header, after.Header);
    }

    // ---- 2. Nút «Xoá» cho chương trình đã hủy ----

    [Fact]
    public async Task T7_010_Cancelled_program_is_hidden_but_keeps_its_details()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await Programs.CreateAsync(Draft("T7-010"));
        var photo = await UploadPngAsync(draft.Id);
        var blob = await BlobNameAsync(photo.Id);
        var cancelled = await MoveToAsync(draft, PromotionStatus.Cancelled);
        Assert.True(cancelled.Status.IsDeletable());

        await Assert.ThrowsAsync<AbpDbConcurrencyException>(() => Programs.DeleteAsync(cancelled.Id, draft.ConcurrencyStamp!));
        await Programs.DeleteAsync(cancelled.Id, cancelled.ConcurrencyStamp!);

        await Assert.ThrowsAsync<EntityNotFoundException<PromotionProgram>>(() => Programs.GetAsync(cancelled.Id));
        Assert.Empty((await Programs.GetListAsync(new() { Search = "T7-010" })).Items);
        Assert.DoesNotContain((await Programs.GetListAsync(new() { Status = PromotionStatus.Cancelled, MaxResultCount = 1000 })).Items,
            x => x.Id == cancelled.Id);
        await WithUnitOfWorkAsync(async () =>
        {
            using (GetRequiredService<IDataFilter>().Disable<ISoftDelete>())
            {
                var row = await Repository<PromotionProgram>().GetAsync(cancelled.Id);
                Assert.Equal((true, PromotionStatus.Cancelled, "T7-010"), (row.IsDeleted, row.Status, row.Code));
            }
            Assert.Single(await Repository<PromotionBreak>().GetListAsync(x => x.PromotionProgramId == cancelled.Id));
            Assert.Single(await Repository<PromotionImage>().GetListAsync(x => x.ProgramId == cancelled.Id));
            Assert.NotNull(await GetRequiredService<IBlobContainer<PromotionImageContainer>>().GetOrNullAsync(blob));
        });
    }

    [Theory]
    [InlineData("T7-011", PromotionStatus.PendingApproval)]
    [InlineData("T7-012", PromotionStatus.Completed)]
    public async Task T7_Server_refuses_to_delete_pending_or_completed_program(string tc, PromotionStatus status)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await MoveToAsync(await Programs.CreateAsync(Draft(tc)), status);
        Assert.False(program.Status.IsDeletable());

        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.DeleteAsync(program.Id, program.ConcurrencyStamp!));

        Assert.Equal(PromotionErrorCodes.PromotionOpenRequired, error.Code);
        Assert.Equal(status, (await Programs.GetAsync(program.Id)).Status);
    }

    [Fact]
    public async Task T7_013_Deleting_a_cancelled_program_requires_the_delete_permission()
    {
        PromotionDto cancelled;
        using (Principal.Change(await GetPrincipalAsync()))
            cancelled = await MoveToAsync(await Programs.CreateAsync(Draft("T7-013")), PromotionStatus.Cancelled);
        await CreateActorAsync("t7-013", null, AbpDemoPermissions.Promotions.Cancel, AbpDemoPermissions.Promotions.Update);

        using (Principal.Change(await GetPrincipalAsync("t7-013")))
        {
            await VerifyPermissionAsync(AbpDemoPermissions.Promotions.Delete, false);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Programs.DeleteAsync(cancelled.Id, cancelled.ConcurrencyStamp!));
        }

        using (Principal.Change(await GetPrincipalAsync()))
            Assert.Equal(PromotionStatus.Cancelled, (await Programs.GetAsync(cancelled.Id)).Status);
    }

    [Fact]
    public async Task T7_020_Past_order_budget_history_and_excel_keep_the_deleted_program()
    {
        using var culture = CultureHelper.Use("vi");
        using var admin = Principal.Change(await GetPrincipalAsync());
        var customer = Assert.Single(await Lookups.GetCustomersAsync("KH001"));
        var input = new SalesOrderInput
        {
            CustomerId = customer.Id!.Value, OrderDate = TestDate,
            Lines = [await OrderLineAsync("SP001", "THUNG", 5, 240_000)]
        };
        var order = await Orders.CreateAsync(input);
        var before = await Orders.GetAsync(order.Header.Id);
        var gold = Assert.Single(before.Applied, x => x.Code == "TET27-VANG");
        var gift = Assert.Single(before.Applied, x => x.Code == "TET27-THUNG");
        Assert.Equal(30_000m, gold.Awards.Sum(x => x.Discount));
        Assert.Equal(6m, gift.Awards.SelectMany(x => x.Gifts).Sum(x => x.Quantity));
        var budgetId = Assert.Single((await T7Budgets.GetListAsync(new() { Search = "NS-TIEN" })).Items).Id;

        foreach (var code in new[] { "TET27-VANG", "TET27-THUNG" })
        {
            var program = await FindProgramAsync(code);
            var cancelled = await Programs.CancelAsync(program.Id, Version(program));
            await Programs.DeleteAsync(cancelled.Id, cancelled.ConcurrencyStamp!);
            Assert.Empty((await Programs.GetListAsync(new() { Search = code })).Items);
        }

        // Chi tiết đơn cũ: mã, tên, tiền giảm, quà, dòng hàng tặng và tổng tiền giữ nguyên.
        var after = await Orders.GetAsync(order.Header.Id);
        Assert.Equal(Applied(before.Applied), Applied(after.Applied));
        Assert.Equal(gold.Description, Assert.Single(after.Applied, x => x.Code == "TET27-VANG").Description);
        Assert.Equal(gold.Explanation, Assert.Single(after.Applied, x => x.Code == "TET27-VANG").Explanation);
        Assert.Equal(before.Discounts, after.Discounts);
        Assert.Equal(before.Lines, after.Lines);
        Assert.Equal(before.Header, after.Header);
        Assert.Contains(after.Lines, x => x.IsFreeItem && x.PromotionProgramId == gift.ProgramId && x.Quantity == 6);

        // Lịch sử ngân sách và tệp Excel vẫn ghi mã, tên chương trình.
        var budget = await T7Budgets.GetAsync(budgetId);
        var usage = Assert.Single(budget.History);
        Assert.Equal((order.Header.OrderNo, "TET27-VANG", gold.Description, 30_000m),
            (usage.OrderNo, usage.ProgramCode, usage.ProgramDescription, usage.Cost));
        var link = Assert.Single(budget.UsedBy, x => x.Code == "TET27-VANG");
        Assert.True(link.ProgramDeleted);
        Assert.Equal(gold.Description, link.Description);
        using (var export = await T7BudgetExcel.ExportAsync(new(), budgetId))
        using (var book = new XLWorkbook(export.GetStream()))
        {
            var history = book.Worksheet("Lịch sử sử dụng");
            Assert.Equal(order.Header.OrderNo, history.Cell("B4").GetString());
            Assert.Equal("TET27-VANG · " + gold.Description, history.Cell("E4").GetString());
            Assert.Equal(30_000, history.Cell("F4").GetDouble());
        }

        // Hủy đơn cũ vẫn hoàn đúng ngân sách dù chương trình đã xoá.
        var refunded = await Orders.CancelAsync(order.Header.Id, after.ConcurrencyStamp);
        Assert.Equal(SalesOrderStatus.Cancelled, refunded.Header.Status);
        Assert.Equal(0m, (await T7Budgets.GetAsync(budgetId)).Budget.Used);
        Assert.Equal(Applied(before.Applied), Applied(refunded.Applied));
    }

    [Fact]
    public async Task T7_021_Code_of_a_deleted_program_cannot_be_reused()
    {
        using var culture = CultureHelper.Use("vi");
        using var admin = Principal.Change(await GetPrincipalAsync());
        var cancelled = await MoveToAsync(await Programs.CreateAsync(Draft("T7-021")), PromotionStatus.Cancelled);
        await Programs.DeleteAsync(cancelled.Id, cancelled.ConcurrencyStamp!);

        var created = await Assert.ThrowsAsync<BusinessException>(() => Programs.CreateAsync(Draft(" t7-021 ")));
        Assert.Equal((PromotionErrorCodes.PromotionCodeDeleted, "T7-021"), (created.Code, created.Data["Code"]));
        var message = GetRequiredService<IStringLocalizer<AbpDemoResource>>()[created.Code!].Value
            .Replace("{Code}", (string)created.Data["Code"]!);
        Assert.Equal("Mã T7-021 đã dùng cho một chương trình đã xoá nên không dùng lại được. Hãy chọn mã khác.", message);

        var other = await Programs.CreateAsync(Draft("T7-021-KHAC"));
        other.Code = "T7-021";
        var renamed = await Assert.ThrowsAsync<BusinessException>(() => Programs.UpdateAsync(other.Id, other));
        Assert.Equal(PromotionErrorCodes.PromotionCodeDeleted, renamed.Code);
        Assert.Equal("T7-021-KHAC", (await Programs.GetAsync(other.Id)).Code);

        using var book = await TemplateAsync("T7-021");
        var imported = await ImportAsync(book);
        Assert.Equal(0, imported.ImportedCount);
        AssertWorkbookIssue(imported, ProgramSheet, 4, null, "chương trình đã xoá");

        // Mã của chương trình còn hiệu lực vẫn báo như cũ.
        var live = await Assert.ThrowsAsync<BusinessException>(() => Programs.CreateAsync(Draft("TET27-NGK")));
        Assert.Equal(PromotionErrorCodes.PromotionCodeExists, live.Code);
    }

    [Fact]
    public async Task T7_022_Program_that_excluded_a_deleted_program_stays_editable()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var target = await Programs.CreateAsync(Draft("T7-022-BI-LOAI"));
        var editorDraft = Draft("T7-022-MO");
        editorDraft.ExcludedPromotionIds = [target.Id];
        var editor = await Programs.CreateAsync(editorDraft);
        var completedDraft = Draft("T7-022-XONG");
        completedDraft.ExcludedPromotionIds = [target.Id];
        var completed = await MoveToAsync(await Programs.CreateAsync(completedDraft), PromotionStatus.Completed);
        var cancelled = await MoveToAsync(target, PromotionStatus.Cancelled);
        var stale = await Programs.GetAsync(editor.Id);
        Assert.Equal(new[] { target.Id }, stale.ExcludedPromotionIds);

        await Programs.DeleteAsync(cancelled.Id, cancelled.ConcurrencyStamp!);

        var reopened = await Programs.GetAsync(editor.Id);
        Assert.Empty(reopened.ExcludedPromotionIds);
        Assert.Empty((await Programs.GetAsync(completed.Id)).ExcludedPromotionIds);
        Assert.DoesNotContain(await Lookups.GetExclusionsAsync(editor.Id), x => x.Id == target.Id);
        reopened.Description = "Đã sửa sau khi xoá chương trình bị loại trừ";
        var saved = await Programs.UpdateAsync(editor.Id, reopened);
        Assert.Equal(reopened.Description, saved.Description);
        Assert.Empty(saved.ExcludedPromotionIds);

        // Màn sửa mở từ trước khi xoá vẫn giữ mã cũ: lưu thì nhận lời báo dễ hiểu, không lỗi máy chủ.
        stale.ConcurrencyStamp = saved.ConcurrencyStamp;
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.UpdateAsync(editor.Id, stale));
        Assert.Equal(PromotionErrorCodes.PromotionExclusionInvalid, error.Code);
    }

    private static SavePromotionDto ExpiredDraft(string code)
    {
        var draft = Draft(code);
        draft.FromDate = TestDate.AddDays(-30);
        draft.PromoEndDate = true;
        draft.ToDate = TestDate.AddDays(-1);
        return draft;
    }

    private static List<(string Code, string Description, decimal Discount, decimal Gifts)> Applied(PromotionSimulationDto result) =>
        Applied(result.Applied);

    private static List<(string Code, string Description, decimal Discount, decimal Gifts)> Applied(IEnumerable<PromotionAppliedDto> applied) =>
        applied.Select(x => (x.Code, x.Description, x.Awards.Sum(a => a.Discount), x.Awards.SelectMany(a => a.Gifts).Sum(g => g.Quantity)))
            .OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
}
