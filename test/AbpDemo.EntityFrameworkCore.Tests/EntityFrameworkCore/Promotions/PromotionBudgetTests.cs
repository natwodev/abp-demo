using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using AbpDemo.Settings;
using ClosedXML.Excel;
using Volo.Abp;
using Volo.Abp.Content;
using Volo.Abp.Data;
using Volo.Abp.Localization;
using Volo.Abp.PermissionManagement;
using Volo.Abp.SettingManagement;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class PromotionBudgetTests : AbpDemoEntityFrameworkCoreTestBase
{
    private IPromotionBudgetAppService Budgets => GetRequiredService<IPromotionBudgetAppService>();
    private IPromotionBudgetExcelAppService Excel => GetRequiredService<IPromotionBudgetExcelAppService>();
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();

    [Fact]
    public async Task Stale_versions_conflict_with_charges_refunds_and_allocation_edits()
    {
        var item = Assert.Single((await Budgets.GetListAsync(new() { Search = "NS-TIEN", Status = BudgetStatus.Completed })).Items);
        var initial = await Budgets.GetAsync(item.Id);
        Assert.NotEmpty(initial.UsedBy);
        var orderInput = await SampleOrderAsync();
        var order = await Orders.CreateAsync(orderInput);

        await ErrorAsync("Concurrency", () => Budgets.ReopenAsync(item.Id, new(initial.ConcurrencyStamp)));
        var charged = await Budgets.GetAsync(item.Id);
        Assert.Equal(30_000, charged.Budget.Used);
        Assert.Equal(charged.Budget.Total - charged.Budget.Used, charged.Budget.Remaining);
        Assert.Equal(order.Header.OrderNo, Assert.Single(charged.History).OrderNo);
        var opened = await Budgets.ReopenAsync(item.Id, new(charged.ConcurrencyStamp));
        Assert.Equal(BudgetStatus.Open, opened.Budget.Status);
        var link = Assert.Single(opened.UsedBy, x => x.Code == "TET27-VANG");
        var lookup = GetRequiredService<IPromotionLookupAppService>();
        Assert.DoesNotContain(await lookup.GetBudgetsAsync(PromoBy.A, orderInput.OrderDate), x => x.Id == item.Id);
        var existingChoice = Assert.Single(await lookup.GetBudgetsAsync(PromoBy.A, orderInput.OrderDate, link.ProgramId),
            x => x.Id == item.Id);
        Assert.Equal(opened.Budget.Remaining, existingChoice.Remaining);
        Assert.False(existingChoice.IsEligible);
        var gate = Assert.Single((await Orders.SimulateAsync(orderInput)).Rejected, x => x.Code == "TET27-VANG");
        Assert.Equal(BudgetRejectionCause.Open, gate.Trace!.Budget!.Cause);

        var edit = Edit(opened);
        edit.Total = opened.Budget.Used - 1;
        await ErrorAsync("Total", () => Budgets.UpdateAsync(item.Id, edit));
        edit = Edit(await Budgets.GetAsync(item.Id));
        edit.Allocations.Single(x => x.TargetId == opened.Allocations.Single(a => a.HasUsage).TargetId).Amount = 1;
        await ErrorAsync("BelowUsed", () => Budgets.UpdateAsync(item.Id, edit));

        var editorOne = Edit(await Budgets.GetAsync(item.Id));
        var editorTwo = Edit(await Budgets.GetAsync(item.Id));
        editorOne.Allocations[0].Amount += 100;
        editorOne.Allocations[1].Amount -= 100;
        var edited = await Budgets.UpdateAsync(item.Id, editorOne);
        Assert.Equal(opened.Budget.Allocated, edited.Budget.Allocated);
        Assert.NotEqual(editorOne.ConcurrencyStamp, edited.ConcurrencyStamp);
        Assert.Equal(charged.Budget.Used, edited.Budget.Used);
        Assert.Equal(charged.Allocations.Select(x => x.Used), edited.Allocations.Select(x => x.Used));
        editorTwo.Description = "Thay đổi từ lượt đã cũ";
        await ErrorAsync("Concurrency", () => Budgets.UpdateAsync(item.Id, editorTwo));

        var editorDuringRefund = Edit(edited);
        await Orders.CancelAsync(order.Header.Id);
        await ErrorAsync("Concurrency", () => Budgets.UpdateAsync(item.Id, editorDuringRefund));
        var refunded = await Budgets.GetAsync(item.Id);
        Assert.Equal(0, refunded.Budget.Used);
        Assert.Equal(refunded.Budget.Total, refunded.Budget.Remaining);
        Assert.Equal(SalesOrderStatus.Cancelled, Assert.Single(refunded.History).Status);
        Assert.Equal(30_000, Assert.Single(refunded.History).Cost);
        using (var export = await Excel.ExportAsync(new(), item.Id))
        using (var book = new XLWorkbook(export.GetStream()))
        {
            var history = book.Worksheet("Lịch sử sử dụng");
            Assert.Equal(order.Header.OrderNo, history.Cell("B4").GetString());
            Assert.Equal(30_000, history.Cell("F4").GetDouble());
            Assert.Equal("Đã hủy · Đã hoàn", history.Cell("G4").GetString());
        }

        var remove = Edit(refunded);
        var historicallyUsed = Assert.Single(refunded.Allocations, x => x.HasUsage);
        Assert.Equal(0, historicallyUsed.Used);
        remove.Allocations.RemoveAll(x => x.TargetId == historicallyUsed.TargetId);
        await ErrorAsync("RemoveUsed", () => Budgets.UpdateAsync(item.Id, remove));

        var changeUnit = Edit(await Budgets.GetAsync(item.Id));
        changeUnit.ApplyFor = BudgetUnit.Portion;
        await ErrorAsync("TypeLocked", () => Budgets.UpdateAsync(item.Id, changeUnit));
        var latest = await Budgets.GetAsync(item.Id);
        await ErrorAsync("InUse", () => Budgets.DeleteAsync(item.Id, latest.ConcurrencyStamp));
    }

    [Fact]
    public async Task Draft_lifecycle_enforces_codes_status_dates_and_allocation_limits()
    {
        var targets = await Budgets.GetTargetsAsync();
        var company = targets.Companies[0].Id!.Value;
        var input = Draft(" new-budget ");
        input.ToDate = input.FromDate.AddDays(-1);
        await ErrorAsync("Dates", () => Budgets.CreateAsync(input));
        input.ToDate = input.FromDate.AddDays(1);
        input.Allocations = [new() { TargetId = company, Amount = input.Total + 1 }];
        await ErrorAsync("Overallocated", () => Budgets.CreateAsync(input));
        input.Allocations[0].Amount = 1;
        input.Allocations.Add(new() { TargetId = company, Amount = 1 });
        await ErrorAsync("DuplicateTarget", () => Budgets.CreateAsync(input));
        input.Allocations.RemoveAt(1);

        var opened = await Budgets.CreateAsync(input);
        Assert.Equal("NEW-BUDGET", opened.Budget.Code);
        Assert.Equal(BudgetStatus.Open, opened.Budget.Status);
        Assert.Equal(1, opened.Budget.Allocated);
        await ErrorAsync("Duplicate", () => Budgets.CreateAsync(Draft("new-budget")));
        var completed = await Budgets.CompleteAsync(opened.Budget.Id, new(opened.ConcurrencyStamp));
        await ErrorAsync("Locked", () => Budgets.UpdateAsync(completed.Budget.Id, Edit(completed)));
        var refreshed = await Budgets.GetAsync(completed.Budget.Id);
        var editable = await Budgets.ReopenAsync(refreshed.Budget.Id, new(refreshed.ConcurrencyStamp));
        await Budgets.DeleteAsync(editable.Budget.Id, editable.ConcurrencyStamp);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "new-budget" })).Items);
    }

    [Fact]
    public async Task Missing_distributor_allocation_rejects_but_empty_allocations_use_shared_budget()
    {
        using var culture = CultureHelper.Use("vi");
        var item = Assert.Single((await Budgets.GetListAsync(new() { Search = "NS-TIEN" })).Items);
        var orderInput = await SampleOrderAsync();
        var initial = await Budgets.GetAsync(item.Id);
        var allocatedPreview = await Orders.SimulateAsync(orderInput);
        Assert.Contains("Trừ 30.000 ₫ vào “Ngân sách giảm tiền Tết” (cả phần phân bổ).",
            Assert.Single(allocatedPreview.Applied, x => x.Code == "TET27-VANG").Explanation);

        var opened = await Budgets.ReopenAsync(item.Id, new(initial.ConcurrencyStamp));
        var lowAllocation = Edit(opened);
        var distributor = (await Budgets.GetTargetsAsync()).Companies.Single(x => x.Code == "NPP1");
        lowAllocation.Allocations.Single(x => x.TargetId == distributor.Id).Amount = 29_000;
        var lowered = await Budgets.UpdateAsync(item.Id, lowAllocation);
        var limited = await Budgets.CompleteAsync(item.Id, new(lowered.ConcurrencyStamp));
        var shortfall = Assert.Single((await Orders.SimulateAsync(orderInput)).Rejected, x => x.Code == "TET27-VANG");
        Assert.Contains($"Phần phân bổ cho {distributor.Name} trong ngân sách", shortfall.Explanation);
        Assert.Equal(BudgetRejectionCause.Insufficient, shortfall.Trace!.Budget!.Cause);

        var reopenedLimited = await Budgets.ReopenAsync(item.Id, new(limited.ConcurrencyStamp));
        var onlyAnotherDistributor = Edit(reopenedLimited);
        onlyAnotherDistributor.Allocations.RemoveAll(x => x.TargetId == opened.Allocations.Single(a => a.Code == "NPP1").TargetId);
        var edited = await Budgets.UpdateAsync(item.Id, onlyAnotherDistributor);
        var completed = await Budgets.CompleteAsync(item.Id, new(edited.ConcurrencyStamp));
        var preview = await Orders.SimulateAsync(orderInput);
        var rejected = Assert.Single(preview.Rejected, x => x.Code == "TET27-VANG");
        Assert.Equal(PromotionReason.BudgetExhausted, rejected.Reason);
        Assert.Equal(BudgetRejectionCause.MissingAllocation, rejected.Trace!.Budget!.Cause);
        Assert.Equal(0, rejected.Trace.Budget.Available);
        Assert.Equal(30_000, rejected.Trace.Budget.Required);
        Assert.Contains("NS-TIEN", rejected.Explanation);
        Assert.Contains(distributor.Name, rejected.Explanation);
        Assert.Contains("còn 0 ₫, cần 30.000 ₫", rejected.Explanation!, StringComparison.OrdinalIgnoreCase);

        var reopened = await Budgets.ReopenAsync(item.Id, new(completed.ConcurrencyStamp));
        var useShared = Edit(reopened);
        useShared.Allocations.Clear();
        var shared = await Budgets.UpdateAsync(item.Id, useShared);
        await Budgets.CompleteAsync(item.Id, new(shared.ConcurrencyStamp));
        var saved = await Orders.CreateAsync(orderInput);
        var applied = Assert.Single(saved.Applied, x => x.Code == "TET27-VANG");
        Assert.Contains("Trừ 30.000 ₫ vào “Ngân sách giảm tiền Tết”.", applied.Explanation);
        var charge = Assert.Single(saved.Discounts, x => x.PromotionBudgetId == item.Id);
        Assert.Equal(30_000, charge.BudgetCost);
        var consumed = await Budgets.GetAsync(item.Id);
        Assert.Equal(30_000, consumed.Budget.Used);
        Assert.Empty(consumed.Allocations);

        await GetRequiredService<IDataSeeder>().SeedAsync();
        Assert.Empty((await Budgets.GetAsync(item.Id)).Allocations);
    }

    [Fact]
    public async Task Excel_checks_before_import_and_rolls_back_the_entire_invalid_file()
    {
        using var template = await Excel.GetTemplateAsync();
        using var workbook = new XLWorkbook(template.GetStream());
        var budgets = workbook.Worksheet("Ngân sách");
        var allocations = workbook.Worksheet("Phân bổ");
        Assert.True(budgets.Cell("A4").IsEmpty());
        Assert.NotEmpty(budgets.DataValidations);
        Assert.NotNull(workbook.Worksheet("Lịch sử sử dụng"));
        var target = (await Budgets.GetTargetsAsync()).Companies[0];
        Fill(budgets.Row(4), "XLS-BUDGET-1");
        Fill(budgets.Row(5), "XLS-BUDGET-2");
        allocations.Cell("A4").Value = "XLS-BUDGET-2";
        allocations.Cell("B4").Value = target.Code;
        allocations.Cell("C4").Value = "1.000.000";

        using var invalidWorkbook = SaveWorkbook(workbook);
        using (var invalid = Payload(invalidWorkbook))
        {
            var result = await Excel.ImportAsync(new(invalid));
            Assert.Contains(result.Errors, x => x.Sheet == "Phân bổ" && x.Row == 4 && x.Column == "Số phân bổ");
        }
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "XLS-BUDGET-" })).Items);
        allocations.Cell("C4").Value = 42.125;
        using var validWorkbook = SaveWorkbook(workbook);
        using (var valid = Payload(validWorkbook))
            Assert.True((await Excel.CheckImportAsync(new(valid))).IsValid);
        Assert.Empty((await Budgets.GetListAsync(new() { Search = "XLS-BUDGET-" })).Items);
        using (var valid = Payload(validWorkbook))
        {
            var result = await Excel.ImportAsync(new(valid));
            Assert.True(result.IsValid);
            Assert.Equal(2, result.ImportedCount);
        }

        var imported = Assert.Single((await Budgets.GetListAsync(new() { Search = "XLS-BUDGET-2" })).Items);
        Assert.Equal(BudgetStatus.Open, imported.Status);
        Assert.Equal(42.125m, imported.Allocated);
        using var export = await Excel.ExportAsync(new() { Search = "XLS-BUDGET-2" });
        using var exported = new XLWorkbook(export.GetStream());
        Assert.Equal(imported.Code, exported.Worksheet("Ngân sách").Cell("A4").GetString());
        Assert.Equal(target.Code, exported.Worksheet("Phân bổ").Cell("B4").GetString());
        Assert.Equal(42.125, exported.Worksheet("Phân bổ").Cell("C4").GetDouble());

        static void Fill(IXLRow row, string code)
        {
            row.Cell(1).Value = code;
            row.Cell(2).Value = "Ngân sách kiểm tra Excel";
            row.Cell(3).Value = "Company";
            row.Cell(4).Value = "Quantity";
            row.Cell(5).Value = "01/12/2026";
            row.Cell(6).Value = "2027-01-31";
            row.Cell(7).Value = 100;
        }
    }

    [Fact]
    public async Task Budget_permission_seed_upgrades_existing_roles_once_and_keeps_revocation()
    {
        const string roleProvider = "R";
        const string role = "TruongPhongKD";
        var permissions = GetRequiredService<IPermissionManager>();
        var settings = GetRequiredService<ISettingManager>();
        var seeder = GetRequiredService<IDataSeeder>();
        await WithUnitOfWorkAsync(async () =>
        {
            await settings.SetGlobalAsync(AbpDemoSettingDefinitionProvider.BudgetPermissionSeed, "0");
            await permissions.SetForRoleAsync(role, AbpDemoPermissions.Promotions.Budgets, false);
        });
        await seeder.SeedAsync();
        Assert.True((await permissions.GetAsync(AbpDemoPermissions.Promotions.Budgets, roleProvider, role)).IsGranted);
        Assert.False((await permissions.GetAsync(AbpDemoPermissions.Promotions.BudgetsManage, roleProvider, role)).IsGranted);
        Assert.True((await permissions.GetAsync(AbpDemoPermissions.Promotions.Budgets, roleProvider, "GiamDocKD")).IsGranted);
        Assert.True((await permissions.GetAsync(AbpDemoPermissions.Promotions.BudgetsManage, roleProvider, "admin")).IsGranted);

        await WithUnitOfWorkAsync(() => permissions.SetForRoleAsync(role, AbpDemoPermissions.Promotions.Budgets, false));
        await seeder.SeedAsync();
        Assert.False((await permissions.GetAsync(AbpDemoPermissions.Promotions.Budgets, roleProvider, role)).IsGranted);
    }

    private async Task<SalesOrderInput> SampleOrderAsync()
    {
        var lookup = GetRequiredService<IPromotionLookupAppService>();
        var customer = Assert.Single(await lookup.GetCustomersAsync("KH001"));
        var product = Assert.Single(await lookup.GetProductsAsync("SP001"));
        var unit = Assert.Single(await lookup.GetUnitsAsync(product.Id), x => x.Code == "THUNG");
        return new()
        {
            CustomerId = customer.Id!.Value, OrderDate = new(2026, 12, 7),
            Lines = [new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = 5 }]
        };
    }

    private static SavePromotionBudgetDto Draft(string code) => new()
    {
        Code = code, Description = "Ngân sách kiểm tra", FromDate = new(2026, 12, 1),
        ToDate = new(2027, 1, 31), Total = 100
    };

    private static SavePromotionBudgetDto Edit(PromotionBudgetDetailDto detail) => new()
    {
        ConcurrencyStamp = detail.ConcurrencyStamp, Code = detail.Budget.Code, Description = detail.Budget.Description,
        FromDate = detail.Budget.FromDate, ToDate = detail.Budget.ToDate, Total = detail.Budget.Total,
        ApplyFor = detail.Budget.ApplyFor, AllocateTo = detail.Budget.AllocateTo,
        Allocations = detail.Allocations.Select(x => new SavePromotionBudgetAllocationDto { TargetId = x.TargetId, Amount = x.Amount }).ToList()
    };

    private static async Task ErrorAsync(string key, Func<Task> action) =>
        Assert.Equal("AbpDemo:Budget" + key, (await Assert.ThrowsAsync<BusinessException>(action)).Code);

    private static MemoryStream SaveWorkbook(XLWorkbook workbook)
    {
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private static RemoteStreamContent Payload(MemoryStream stream) =>
        new(new MemoryStream(stream.ToArray()), "budget.xlsx");
}
