using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Volo.Abp;
using Volo.Abp.AspNetCore.ExceptionHandling;
using Volo.Abp.Authorization;
using Volo.Abp.BlobStoring;
using Volo.Abp.Content;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Localization;
using Volo.Abp.Security.Claims;
using Volo.Abp.Settings;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class PromotionV2Tests : AbpDemoEntityFrameworkCoreTestBase
{
    private readonly IPromotionAppService programs;
    private readonly IPromotionApprovalSetupAppService setup;
    private readonly IPromotionImageAppService images;
    private readonly IPromotionExcelAppService excel;
    private readonly IPromotionLookupAppService lookups;
    private readonly ISalesOrderAppService orders;

    public PromotionV2Tests()
    {
        programs = GetRequiredService<IPromotionAppService>();
        setup = GetRequiredService<IPromotionApprovalSetupAppService>();
        images = GetRequiredService<IPromotionImageAppService>();
        excel = GetRequiredService<IPromotionExcelAppService>();
        lookups = GetRequiredService<IPromotionLookupAppService>();
        orders = GetRequiredService<ISalesOrderAppService>();
    }

    [Fact]
    public async Task Approval_uses_live_roles_snapshots_levels_and_rejects_duplicate_or_self_approval()
    {
        using var admin = Principal.Change(await PrincipalAsync("admin", "admin"));
        await setup.UpdateLevelsAsync(new([
            new(1, "Trưởng phòng thử", "TruongPhongKD", false), new(2, "Giám đốc thử", "GiamDocKD", true)
        ]));
        var draft = await programs.CreateAsync(Draft("APPROVAL"));
        var submitted = await programs.SubmitAsync(draft.Id, Version(draft));
        Assert.Equal(PromotionStatus.PendingApproval, submitted.Status);
        Assert.Equal(0, submitted.DocStatus);
        Assert.Equal("admin", submitted.Approval!.SubmittedByName);
        Assert.Equal("Trưởng phòng thử", submitted.Approval.Steps[0].LevelName);
        Assert.False(submitted.Approval.CanDecide);
        var decision = Decision(submitted);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => programs.ApproveAsync(draft.Id, decision));
        await Assert.ThrowsAsync<BusinessException>(() => programs.UpdateAsync(draft.Id, submitted));
        await Assert.ThrowsAsync<BusinessException>(() => programs.DeleteAsync(draft.Id, submitted.ConcurrencyStamp!));

        await setup.UpdateLevelsAsync(new([new(1, "Cấu hình mới", "GiamDocKD", true)]));
        using (Principal.Change(await PrincipalAsync("giamdoc", "TruongPhongKD")))
        {
            // Màn dịch mã lỗi thành lời; không có mã thì chỉ hiện «lỗi nội bộ».
            var refused = await Assert.ThrowsAsync<AbpAuthorizationException>(() => programs.ApproveAsync(draft.Id, decision));
            Assert.Equal(PromotionErrorCodes.ApprovalNotAllowed, refused.Code);
            var recall = await Assert.ThrowsAsync<AbpAuthorizationException>(() => programs.RecallAsync(draft.Id, Version(submitted)));
            Assert.Equal(PromotionErrorCodes.ApprovalRecallNotAllowed, recall.Code);
            // Đúng câu mà màn hiện (PromotionUiComponent đưa lỗi qua cùng bộ chuyển này).
            var converter = GetRequiredService<IExceptionToErrorInfoConverter>();
            using (CultureHelper.Use("vi"))
            {
                Assert.Contains("không còn quyền duyệt", converter.Convert(refused, _ => { }).Message);
                Assert.Contains("thu hồi", converter.Convert(recall, _ => { }).Message);
            }
            using (CultureHelper.Use("en"))
                Assert.Contains("no longer allowed to approve", converter.Convert(refused, _ => { }).Message);
        }

        PromotionDto advanced;
        using (Principal.Change(await PrincipalAsync("truongphong")))
        {
            Assert.Equal(1, await programs.GetAwaitingMyApprovalCountAsync());
            var queue = await programs.GetListAsync(new() { AwaitingMyApproval = true });
            Assert.Equal(new PromotionPendingStepDto(1, 2, "Trưởng phòng thử"), Assert.Single(queue.Items).PendingStep);
            advanced = await programs.ApproveAsync(draft.Id, decision);
            Assert.Equal(0, await programs.GetAwaitingMyApprovalCountAsync());
            Assert.NotEqual(submitted.ConcurrencyStamp, advanced.ConcurrencyStamp);
            Assert.Equal(PromotionStatus.PendingApproval, advanced.Status);
            await Assert.ThrowsAsync<AbpDbConcurrencyException>(() => programs.ApproveAsync(draft.Id, decision));
            Assert.Equal(PromotionErrorCodes.ApprovalStepChanged,
                (await Assert.ThrowsAsync<BusinessException>(() =>
                    programs.ApproveAsync(draft.Id, decision with { ConcurrencyStamp = advanced.ConcurrencyStamp! }))).Code);
        }

        using (Principal.Change(await PrincipalAsync("giamdoc")))
        {
            var pending = Decision(advanced);
            Assert.Equal(PromotionErrorCodes.ApprovalComment,
                (await Assert.ThrowsAsync<BusinessException>(() => programs.RejectAsync(draft.Id, pending))).Code);
            advanced = await programs.RejectAsync(draft.Id, pending with { Comment = " Cần đổi mức. " });
        }
        Assert.Equal(PromotionStatus.Rejected, advanced.Status);
        var rejected = Assert.Single(advanced.Approval!.Steps, x => x.Status == PromotionApprovalStatus.Rejected);
        Assert.Equal("Cần đổi mức.", rejected.Comment);
        Assert.Equal("Giám đốc thử", rejected.LevelName);
        Assert.Equal("giamdoc", rejected.DecidedByName);
        Assert.Equal("Cần đổi mức.", Assert.Single(await programs.GetHistoryAsync(draft.Id),
            x => x.Action == PromotionAction.Rejected).Note);

        advanced.Description = "Chương trình sửa sau khi bị từ chối";
        var edited = await programs.UpdateAsync(draft.Id, advanced);
        var resubmitted = await programs.SubmitAsync(edited.Id, Version(edited));
        Assert.Equal(2, resubmitted.Approval!.SubmissionNo);
        Assert.Equal("Cấu hình mới", Assert.Single(resubmitted.Approval.Steps, x => x.SubmissionNo == 2).LevelName);
        var recalled = await programs.RecallAsync(draft.Id, Version(resubmitted));
        Assert.Equal(PromotionStatus.Open, recalled.Status);
        Assert.Equal(PromotionApprovalStatus.Recalled, Assert.Single(recalled.Approval!.Steps, x => x.SubmissionNo == 2).Status);

        var finalSubmission = await programs.SubmitAsync(draft.Id, Version(recalled));
        using (Principal.Change(await PrincipalAsync("giamdoc")))
        {
            var completed = await programs.ApproveAsync(draft.Id, Decision(finalSubmission));
            Assert.Equal(PromotionStatus.Completed, completed.Status);
            Assert.Equal(1, completed.DocStatus);
            Assert.Null((await programs.GetDuplicateAsync(draft.Id)).Approval);
            Assert.Equal(PromotionStatus.Cancelled, (await programs.CancelAsync(draft.Id, Version(completed))).Status);
        }
    }

    [Fact]
    public async Task Seed_is_idempotent_and_does_not_resurrect_removed_levels_or_admin_memberships()
    {
        Assert.Equal("vi", await GetRequiredService<ISettingProvider>().GetOrNullAsync("Abp.Localization.DefaultLanguage"));
        var expected = await setup.GetLevelsAsync();
        Assert.Equal(new[] { "TruongPhongKD", "GiamDocKD" }, expected.Select(x => x.RoleName));
        Assert.All(expected, x => Assert.True(x.AllowSelfApproval));

        var identity = GetRequiredService<IdentityUserManager>();
        var admin = await identity.FindByNameAsync("admin");
        Assert.True(await identity.IsInRoleAsync(admin!, "TruongPhongKD"));
        await WithUnitOfWorkAsync(async () =>
        {
            var tracked = await identity.FindByNameAsync("admin");
            Assert.True((await identity.RemoveFromRoleAsync(tracked!, "TruongPhongKD")).Succeeded);
        });
        foreach (var (name, role) in new[] { ("truongphong", "TruongPhongKD"), ("giamdoc", "GiamDocKD") })
        {
            var user = await identity.FindByNameAsync(name);
            Assert.NotNull(user);
            Assert.Equal(role, Assert.Single(await identity.GetRolesAsync(user)));
        }

        await setup.UpdateLevelsAsync(new([]));
        await GetRequiredService<IDataSeeder>().SeedAsync();
        await GetRequiredService<IDataSeeder>().SeedAsync();
        Assert.Empty(await setup.GetLevelsAsync());
        Assert.False(await identity.IsInRoleAsync(admin!, "TruongPhongKD"));
        using var signedIn = Principal.Change(await PrincipalAsync("admin"));
        var draft = await programs.CreateAsync(Draft("NO-LEVELS"));
        var completed = await programs.SubmitAsync(draft.Id, Version(draft));
        Assert.Equal(PromotionStatus.Completed, completed.Status);
        Assert.Empty(completed.Approval!.Steps);
    }

    [Fact]
    public async Task Order_preview_can_include_pending_and_rejected_programs_but_saved_order_cannot()
    {
        using var admin = Principal.Change(await PrincipalAsync("admin", "admin"));
        var draft = await programs.CreateAsync(Draft("READ-ONLY-PREVIEW"));
        var input = await OrderInputAsync("KH001", "CHAI", 1, draft.FromDate);
        input.IncludeOpen = true;
        var pending = await programs.SubmitAsync(draft.Id, Version(draft));
        Assert.Equal(draft.Id, Assert.Single((await orders.SimulateAsync(input)).Applied).ProgramId);
        input.IncludeOpen = false;
        Assert.DoesNotContain((await orders.SimulateAsync(input)).Applied, x => x.ProgramId == draft.Id);
        input.IncludeOpen = true;
        var firstOrder = await orders.CreateAsync(input);
        Assert.Equal(0, firstOrder.Header.DiscountTotal);
        Assert.Empty(firstOrder.Applied);
        using (Principal.Change(await PrincipalAsync("truongphong")))
            await programs.RejectAsync(draft.Id, Decision(pending) with { Comment = "Cần kiểm tra thêm" });
        Assert.Equal(draft.Id, Assert.Single((await orders.SimulateAsync(input)).Applied).ProgramId);
        Assert.Equal(0, (await orders.CreateAsync(input)).Header.DiscountTotal);
    }

    [Fact]
    public async Task Excel_round_trips_all_samples_and_nested_rules_using_codes()
    {
        using var culture = CultureHelper.Use("vi");
        var tea = Assert.Single(await lookups.GetProductsAsync("SP001"));
        var seeded = await programs.GetListAsync(new() { MaxResultCount = 100 });
        Assert.Equal(5, seeded.TotalCount);
        var draft = Draft("ROUNDTRIP");
        draft.PromotionType = PromotionType.G;
        draft.PromoBy = PromoBy.AQ;
        draft.PromoEndDate = true;
        draft.ToDate = draft.FromDate.AddDays(5);
        draft.ApplyFor = "P";
        draft.AutoAddFreeItem = true;
        draft.ApplyOnlyThisPromo = true;
        draft.FirstOrderByCustomer = true;
        draft.FirstOrderByPromoProgram = true;
        draft.DeductDiscountedAmountOfQuantity = true;
        draft.PopupToSelectFreeItem = true;
        draft.AllowInSuggestions = true;
        draft.PromoPriorityOrder = -1;
        draft.SelectionMode = SelectionMode.BestDeal;
        draft.ExclusivityGroupCode = "GIFT";
        draft.SuggestionThresholdType = ThresholdType.Percent;
        draft.SuggestionThresholdValue = 91.5m;
        var tier = draft.Breaks[0];
        tier.MaxCount = 5;
        tier.UpperLimit = 500m;
        tier.BreakValue = 100.1255m;
        tier.SuggestedThresholdType = ThresholdType.Quantity;
        tier.SuggestedThresholdValue = 1.2345m;
        tier.FreeItems = [new() { ProductId = tea.Id!.Value, UomId = tea.BaseUomId!.Value, Quantity = 1.25m }];
        draft.ExcludedPromotionIds = [seeded.Items[0].Id];
        var rule = new RuleTree(PromotionRules.Version, new("ANY", [
            new("ALL", [
                new("NOT", [new("PREDICATE", Dimension: "PRODUCT", Operator: "IN", UomCode: "BASE",
                    Values: [new(Id: tea.Id.ToString(), Code: tea.Code, Name: "Trà; 350 ml")])]),
                new("MUST_HAVE", Values: [new(Code: tea.Code, Quantity: 2.125m, UomCode: "BASE"),
                    new(Code: "SP015", Quantity: 1, UomCode: "BASE")])
            ])
        ]));
        draft.RuleTreeJson = JsonSerializer.Serialize(rule, PromotionRules.Json);
        var created = await programs.CreateAsync(draft);
        var originals = (await programs.GetListAsync(new() { MaxResultCount = 100 })).Items;
        using var exported = await excel.ExportAsync(new());
        using var spreadsheet = new XLWorkbook(exported.GetStream());
        var sheet = spreadsheet.Worksheet("Chương trình");
        foreach (var row in sheet.Rows(4, 9))
        {
            Assert.NotEmpty(row.Cell(23).GetString());
            row.Cell(2).Value = "COPY-" + row.Cell(1).GetString();
        }
        using var payload = SaveWorkbook(spreadsheet);
        using (var checkStream = Payload(payload))
        {
            var check = await excel.CheckImportAsync(new(checkStream));
            Assert.True(check.IsValid, Errors(check));
            Assert.Equal(originals.Count, check.ProgramCount);
            Assert.Equal(originals.Count, (await programs.GetListAsync(new())).TotalCount);
        }
        using (var importStream = Payload(payload))
        {
            var result = await excel.ImportAsync(new(importStream));
            Assert.True(result.IsValid, Errors(result));
            Assert.Equal(originals.Count, result.ImportedCount);
        }
        var copies = (await programs.GetListAsync(new() { Search = "COPY-", MaxResultCount = 100 })).Items;
        foreach (var original in originals)
        {
            var source = await programs.GetAsync(original.Id);
            var copied = await programs.GetAsync(Assert.Single(copies, x => x.Code == "COPY-" + source.Code).Id);
            Assert.Equal(source.RuleHash, copied.RuleHash);
            Assert.Equal(PromotionStatus.Open, copied.Status);
            Assert.Equal(BuilderState(source, id => originals.Single(x => x.Id == id).Code),
                BuilderState(copied, id => copies.Single(x => x.Id == id).Code[5..]));
        }
        using var single = await excel.ExportOneAsync(created.Id);
        using (var document = SpreadsheetDocument.Open(single.GetStream(), isEditable: false))
            Assert.Empty(new OpenXmlValidator().Validate(document));
        single.GetStream().Position = 0;
        using var singleBook = new XLWorkbook(single.GetStream());
        Assert.Equal(created.Code, singleBook.Worksheet("Chương trình").Cell("B4").GetString());
        Assert.True(singleBook.Worksheet("Chương trình").Cell("B5").IsEmpty());
        Assert.NotEmpty(singleBook.Worksheet("Chương trình").DataValidations);
        Assert.NotEmpty(singleBook.DefinedNames);
    }

    [Fact]
    public async Task Invalid_import_writes_nothing_and_overwrite_accepts_only_editable_programs()
    {
        using var template = await excel.GetTemplateAsync();
        using var book = new XLWorkbook(template.GetStream());
        var valid = FillWorkbookRow(book, 4, "VALID-IMPORT", "VALID-IMPORT");
        valid.Cell(9).Value = "07/12/2026";
        FillWorkbookRow(book, 5, "BAD-IMPORT", "BAD-IMPORT");
        book.Worksheet("Mức").Cell("D5").Value = "1.000,00";
        using var invalidWorkbook = SaveWorkbook(book);
        using (var payload = Payload(invalidWorkbook))
        {
            var result = await excel.ImportAsync(new(payload));
            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, x => x.Sheet == "Mức" && x.Row == 5 && x.Column == "Giá trị mức");
            Assert.Equal(0, (await programs.GetListAsync(new() { Search = "-IMPORT" })).TotalCount);
        }

        book.Worksheet("Mức").Cell("D5").Value = "1000.50";
        using (var stream = SaveWorkbook(book))
        using (var payload = Payload(stream))
        {
            var result = await excel.ImportAsync(new(payload));
            Assert.True(result.IsValid, Errors(result));
            Assert.Equal(2, result.ImportedCount);
        }

        using (var corrupt = new RemoteStreamContent(new MemoryStream([0, 1, 2, 3]), "bad.xlsx"))
            Assert.False((await excel.CheckImportAsync(new(corrupt))).IsValid);

        var editable = await programs.CreateAsync(Draft("OVERWRITE"));
        using var admin = Principal.Change(await PrincipalAsync("admin", "admin"));
        var pending = await programs.SubmitAsync(editable.Id, Version(editable));
        using var copy = await excel.ExportOneAsync(editable.Id);
        using var workbook = new XLWorkbook(copy.GetStream());
        workbook.Worksheet("Chương trình").Cell("C4").Value = "Mô tả mới";
        using var bytes = SaveWorkbook(workbook);
        using (var file = Payload(bytes))
            Assert.False((await excel.ImportAsync(new(file, true))).IsValid);
        using (Principal.Change(await PrincipalAsync("truongphong")))
            await programs.RejectAsync(editable.Id, Decision(pending) with { Comment = "Cần sửa" });
        using (var file = Payload(bytes))
            Assert.False((await excel.CheckImportAsync(new(file))).IsValid);
        using (var file = Payload(bytes))
            Assert.True((await excel.ImportAsync(new(file, true))).IsValid);
        var saved = await programs.GetAsync(editable.Id);
        Assert.Equal("Mô tả mới", saved.Description);
        Assert.Equal(PromotionStatus.Open, saved.Status);
        Assert.Contains(saved.Approval!.Steps, x => x.Status == PromotionApprovalStatus.Rejected);
    }

    [Fact]
    public async Task Import_reports_child_cell_errors_without_cascading_from_invalid_programs_and_gifts()
    {
        using var template = await excel.GetTemplateAsync();
        using var book = new XLWorkbook(template.GetStream());
        FillWorkbookRow(book, 4, "PARENT", "PARENT").Cell(4).Value = "INVALID";
        book.Worksheet("Mức").Cell("D4").Value = "1.000.000";
        var rule = book.Worksheet("Điều kiện").Row(4);
        rule.Cell(1).Value = "PARENT";
        rule.Cell(2).Value = "1";
        rule.Cell(3).Value = "INVALID";
        FillWorkbookRow(book, 5, "GIFT", "GIFT").Cell(6).Value = "Q";
        var gift = book.Worksheet("Hàng tặng").Row(4);
        gift.Cell(1).Value = "GIFT";
        gift.Cell(2).Value = 1;
        gift.Cell(3).Value = 1;
        gift.Cell(4).Value = "UNKNOWN-PRODUCT";
        gift.Cell(5).Value = "THUNG";
        gift.Cell(6).Value = "1.000.000";
        FillWorkbookRow(book, 6, "ORPHAN", "ORPHAN").Cell(1).Value = "DIFFERENT-KEY";

        using var bytes = SaveWorkbook(book);
        using var file = Payload(bytes);
        var result = await excel.CheckImportAsync(new(file));
        Assert.Equal(6, result.ErrorCount);
        Assert.Contains(result.Errors, x => x.Sheet == "Mức" && x.Row == 4 && x.Column == "Giá trị mức");
        Assert.Contains(result.Errors, x => x.Sheet == "Điều kiện" && x.Row == 4);
        Assert.Equal(2, result.Errors.Count(x => x.Sheet == "Hàng tặng" && x.Row == 4));
        Assert.Equal(1, result.Errors.Count(x => x.Sheet == "Mức" && x.Row == 6));
        Assert.DoesNotContain(result.Errors, x => x.Message.Contains("Thêm hàng tặng", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Images_use_bytes_limit_count_lock_pending_and_keep_builder_stamp()
    {
        var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2 };
        var draft = await programs.CreateAsync(Draft("IMAGES"));
        async Task<PromotionImageDto> Upload(byte[] bytes, string filename)
        {
            using var file = new RemoteStreamContent(new MemoryStream(bytes), filename, "image/png");
            return await images.UploadAsync(draft.Id, file);
        }

        Assert.Equal(PromotionErrorCodes.ImageType,
            (await Assert.ThrowsAsync<BusinessException>(() => Upload("<svg/>"u8.ToArray(), "fake.png"))).Code);
        Assert.Equal(PromotionErrorCodes.ImageSize,
            (await Assert.ThrowsAsync<BusinessException>(() => Upload(new byte[5 * 1024 * 1024 + 1], "large.png"))).Code);
        var first = await Upload(png, "../image.svg");
        Assert.Equal("image.svg", first.FileName);
        Assert.Equal("image/png", first.ContentType);
        using (var download = await images.GetContentAsync(draft.Id, first.Id))
        using (var stream = new MemoryStream())
        {
            await download.GetStream().CopyToAsync(stream);
            Assert.Equal(png, stream.ToArray());
        }
        Assert.Equal("image/jpeg", (await Upload([0xff, 0xd8, 0xff, 0xe0], "test.bin")).ContentType);
        Assert.Equal("image/gif", (await Upload("GIF89a"u8.ToArray(), "test.bin")).ContentType);
        Assert.Equal("image/webp", (await Upload("RIFF0000WEBPVP8X"u8.ToArray(), "test.bin")).ContentType);
        for (var i = 4; i < 10; i++)
            await Upload(png, "same.png");
        Assert.Equal(PromotionErrorCodes.ImageLimit,
            (await Assert.ThrowsAsync<BusinessException>(() => Upload(png, "extra.png"))).Code);
        Assert.Equal(draft.ConcurrencyStamp, (await programs.GetAsync(draft.Id)).ConcurrencyStamp);
        await images.DeleteAsync(draft.Id, first.Id);
        draft.Description = "Bản nháp chưa lưu";
        var saved = await programs.UpdateAsync(draft.Id, draft);
        Assert.Equal(draft.Description, saved.Description);
        var last = await Upload(png, "last.png");
        using var admin = Principal.Change(await PrincipalAsync("admin", "admin"));
        var pending = await programs.SubmitAsync(draft.Id, Version(saved));
        await Assert.ThrowsAsync<BusinessException>(() => images.DeleteAsync(draft.Id, last.Id));
        await Assert.ThrowsAsync<BusinessException>(() => Upload(png, "pending.png"));
        var recalled = await programs.RecallAsync(draft.Id, Version(pending));
        await programs.DeleteAsync(draft.Id, recalled.ConcurrencyStamp!);
        await WithUnitOfWorkAsync(async () =>
        {
            var blobs = GetRequiredService<IBlobContainer<PromotionImageContainer>>();
            Assert.Null(await blobs.GetOrNullAsync(last.Id.ToString("N")));
            Assert.Null(await blobs.GetOrNullAsync(first.Id.ToString("N")));
        });
    }

    [Fact]
    public async Task Explanation_uses_sample_engine_amounts_and_is_preserved_with_the_order()
    {
        using var culture = CultureHelper.Use("vi");
        var input = await OrderInputAsync("KH001", "CHAI", 240, new DateOnly(2026, 12, 7));
        var preview = await orders.SimulateAsync(input);
        var gift = Assert.Single(preview.Applied, x => x.Code == "TET27-THUNG");
        var award = Assert.Single(gift.Awards);
        var counted = Assert.Single(award.Trace!.Lines);
        Assert.Equal(240, counted.Quantity);
        Assert.Equal(10, counted.CountingQuantity);
        Assert.Equal(award.Times, award.Trace.GiftTimes);
        Assert.Contains("240 Chai = 10 Thùng", gift.Explanation);
        Assert.Contains("10 Thùng đủ 1 lần tặng (mỗi 10 Thùng): tặng 1 Thùng Trà chanh 350 ml.", gift.Explanation);
        var sameUnit = await orders.SimulateAsync(await OrderInputAsync("KH001", "THUNG", 10, new(2026, 12, 7)));
        var sameUnitGift = Assert.Single(sameUnit.Applied, x => x.Code == gift.Code);
        Assert.Contains("Hàng đủ điều kiện: Trà chanh 350 ml 10 Thùng (2.400.000 ₫).", sameUnitGift.Explanation);
        Assert.DoesNotContain("10 Thùng = 10 Thùng", sameUnitGift.Explanation);
        var drinkDiscount = Assert.Single(preview.Applied, x => x.Code == "TET27-NGK");
        var discount = Assert.Single(drinkDiscount.Awards);
        var trace = discount.Trace!;
        Assert.Equal(discount.Discount, trace.Percent!.Value * trace.BasisAmount / 100);
        Assert.Contains(trace.Percent.Value.ToString("0.##", CultureInfo.CurrentUICulture) + "% × " + FormatMoney(trace.BasisAmount), drinkDiscount.Explanation);
        Assert.Contains(FormatMoney(discount.Discount), drinkDiscount.Explanation);
        // V14: chương trình hết hạn 30/11/2026 không còn nằm trong «CTKM bị loại» của đơn ngày 07/12/2026.
        Assert.DoesNotContain(preview.Rejected, x => x.Reason == PromotionReason.Expired || x.Code == "KM-HET-HAN");
        var source = await programs.GetAsync(gift.ProgramId);
        var explanation = (await programs.ExplainAsync(source)).Text;
        Assert.Contains("Trà chanh 350 ml", explanation);
        Assert.Contains("Phần còn lại", explanation);
        Assert.Contains("Mua từ 10 Thùng", explanation);
        Assert.DoesNotContain("đơn vị quy đổi", explanation);
        Assert.DoesNotContain("SP001", explanation);

        var saved = await orders.CreateAsync(input);
        await WithUnitOfWorkAsync(async () =>
        {
            var repo = GetRequiredService<IRepository<PromotionProgram, Guid>>();
            var program = await repo.GetAsync(gift.ProgramId);
            program.Description = "Tên khác sau khi lưu";
            await repo.UpdateAsync(program);
        });
        var reopened = await orders.GetAsync(saved.Header.Id);
        Assert.Equal(gift.Explanation, Assert.Single(reopened.Applied, x => x.ProgramId == gift.ProgramId).Explanation);
        Assert.Equal(trace.BasisAmount, Assert.Single(reopened.Applied, x => x.ProgramId == drinkDiscount.ProgramId).Awards[0].Trace!.BasisAmount);

        await WithUnitOfWorkAsync(async () =>
        {
            var logs = GetRequiredService<IRepository<PromotionApplicationLog, Guid>>();
            var log = await logs.GetAsync(x => x.SalesOrderId == saved.Header.Id);
            var ledger = JsonNode.Parse(log.RawJson)!;
            foreach (var entry in ledger["result"]!["applied"]!.AsArray().Concat(ledger["result"]!["rejected"]!.AsArray()))
                entry!.AsObject().Remove("explanation");
            log.RawJson = ledger.ToJsonString();
            await logs.UpdateAsync(log);
        });
        var legacy = await orders.GetAsync(saved.Header.Id);
        Assert.NotEmpty(legacy.Discounts);
        Assert.Empty(legacy.Applied);
        Assert.Empty(legacy.Rejected);
    }

    [Fact]
    public async Task Discount_explanation_mentions_caps_and_rounding_only_when_applied()
    {
        using var culture = CultureHelper.Use("vi");
        var input = await OrderInputAsync("KH001", "THUNG", 10, new(2026, 12, 7));
        await SetDiscountAsync(4, 300_000);
        var plain = await ExplanationAsync();
        Assert.Contains("Giảm 4% × 2.400.000 ₫ = 96.000 ₫.", plain);
        Assert.DoesNotContain("trần", plain);
        Assert.DoesNotContain("làm tròn", plain);

        await SetDiscountAsync(20, 300_000);
        Assert.Contains("Giảm 20% × 2.400.000 ₫ = 480.000 ₫, vượt trần nên chỉ giảm 300.000 ₫.", await ExplanationAsync());

        await SetDiscountAsync(4, 0);
        input.Lines[0].UnitPrice = 240_000.01m;
        Assert.Contains("96.000,004 ₫, làm tròn còn 96.000 ₫.", await ExplanationAsync());

        async Task<string> ExplanationAsync() =>
            Assert.Single((await orders.SimulateAsync(input)).Applied, x => x.Code == "TET27-NGK").Explanation!;

        Task SetDiscountAsync(decimal percent, decimal cap) => WithUnitOfWorkAsync(async () =>
        {
            var program = await GetRequiredService<IRepository<PromotionProgram, Guid>>().GetAsync(x => x.Code == "TET27-NGK");
            var tiers = GetRequiredService<IRepository<PromotionBreak, Guid>>();
            var tier = await tiers.GetAsync(x => x.PromotionProgramId == program.Id && x.Idx == 2);
            tier.Discount = percent;
            tier.UpperLimit = cap;
            await tiers.UpdateAsync(tier);
        });
    }

    private ICurrentPrincipalAccessor Principal => GetRequiredService<ICurrentPrincipalAccessor>();

    private async Task<ClaimsPrincipal> PrincipalAsync(string username, params string[] claimedRoles)
    {
        var user = await GetRequiredService<IdentityUserManager>().FindByNameAsync(username);
        Assert.NotNull(user);
        var claims = new[] { new Claim(AbpClaimTypes.UserId, user.Id.ToString()), new Claim(AbpClaimTypes.UserName, username) }
            .Concat(claimedRoles.Select(x => new Claim(AbpClaimTypes.Role, x)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private async Task<SalesOrderInput> OrderInputAsync(string customerCode, string unitCode, int qty, DateOnly date)
    {
        var customer = Assert.Single(await lookups.GetCustomersAsync(customerCode));
        var product = Assert.Single(await lookups.GetProductsAsync("SP001"));
        var unit = Assert.Single(await lookups.GetUnitsAsync(product.Id), x => x.Code == unitCode);
        return new() { CustomerId = customer.Id!.Value, OrderDate = date,
            Lines = [new() { ProductId = product.Id!.Value, UomId = unit.Id!.Value, Quantity = qty }] };
    }

    private static SavePromotionDto Draft(string code) => new()
    {
        Code = code, Description = "Chương trình kiểm tra", FromDate = new DateOnly(2027, 3, 1),
        Breaks = [new() { Description = "Mức thử", BreakValue = 10, Discount = 5 }]
    };

    private static PromotionVersionDto Version(PromotionDto p) => new(p.ConcurrencyStamp!);

    private static PromotionDecisionDto Decision(PromotionDto p)
    {
        var pending = Assert.Single(p.Approval!.Steps, x => x.Status == PromotionApprovalStatus.Pending);
        return new(p.ConcurrencyStamp!, pending.SubmissionNo, pending.Order);
    }

    private static MemoryStream SaveWorkbook(XLWorkbook book)
    {
        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private static RemoteStreamContent Payload(MemoryStream stream) =>
        new(new MemoryStream(stream.ToArray()), "import.xlsx");

    private static string BuilderState(PromotionDto p, Func<Guid, string> exclusionCode)
    {
        var exclusions = p.ExcludedPromotionIds.Select(exclusionCode).OrderBy(x => x).ToArray();
        p.Code = "";
        p.ConcurrencyStamp = null;
        p.ExcludedPromotionIds = [];
        foreach (var tier in p.Breaks)
        {
            tier.Id = Guid.Empty;
            foreach (var gift in tier.FreeItems)
                gift.Id = Guid.Empty;
        }
        return JsonSerializer.Serialize(new { Draft = (SavePromotionDto)p, Exclusions = exclusions }, PromotionRules.Json);
    }

    private static IXLRow FillWorkbookRow(XLWorkbook book, int row, string key, string code)
    {
        var program = book.Worksheet("Chương trình").Row(row);
        program.Cell(1).Value = key;
        program.Cell(2).Value = code;
        program.Cell(3).Value = "Chương trình thử";
        program.Cell(4).Value = "D";
        program.Cell(6).Value = "A";
        program.Cell(7).Value = "A";
        program.Cell(9).Value = "2026-12-07";
        var tier = book.Worksheet("Mức").Row(row);
        tier.Cell(1).Value = key;
        tier.Cell(2).Value = 1;
        tier.Cell(3).Value = "Mức thử";
        tier.Cell(4).Value = 100;
        tier.Cell(5).Value = 10;
        return program;
    }

    private static string Errors(PromotionExcelResultDto result) =>
        string.Join(Environment.NewLine, result.Errors.Select(x => $"{x.Sheet} / {x.Row} / {x.Column}: {x.Message}"));

    private static string FormatMoney(decimal value) =>
        value.ToString("#,##0.##", CultureInfo.CurrentUICulture) + " ₫";
}
