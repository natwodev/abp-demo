using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Identity;
using Volo.Abp.Security.Claims;
using Volo.Abp.Uow;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT1PromotionTests
{
    private ICurrentPrincipalAccessor Principal => GetRequiredService<ICurrentPrincipalAccessor>();
    private const string GiftWriteFailure = "T1: forced gift insert failure";

    [Fact]
    public async Task T1_192_Program_cannot_exclude_itself()
    {
        var saved = await SaveAndReadAsync(Draft("T1-192"));
        Assert.Empty(saved.ExcludedPromotionIds);
        saved.ExcludedPromotionIds = [saved.Id];
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.UpdateAsync(saved.Id, saved));
        Assert.Equal(PromotionErrorCodes.PromotionExclusionInvalid, error.Code);
        Assert.Empty((await Programs.GetAsync(saved.Id)).ExcludedPromotionIds);
    }

    [Fact]
    public async Task T1_193_Excluded_program_must_exist()
    {
        var draft = Draft("T1-193");
        draft.ExcludedPromotionIds = [Guid.NewGuid()];
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionExclusionInvalid);
    }

    [Fact]
    public async Task T1_194_Duplicate_exclusion_creates_one_relation()
    {
        var draft = Draft("T1-194");
        var excluded = (await FindProgramAsync("TET27-VANG")).Id;
        draft.ExcludedPromotionIds = [excluded, excluded];
        var saved = await SaveAndReadAsync(draft);
        Assert.Equal(excluded, Assert.Single(saved.ExcludedPromotionIds));
        var row = await WithUnitOfWorkAsync(() =>
            Repo<PromotionExclusion>().GetAsync(x => x.PromotionProgramId == saved.Id));
        Assert.Equal(excluded, row.ExcludedPromotionProgramId);
    }

    [Fact]
    public async Task T1_229_Delete_open_program_removes_its_details()
    {
        var program = await Programs.CreateAsync(await CompleteDetailDraftAsync("T1-229"));
        var before = await CountDetailsAsync(program.Id);
        Assert.Equal((1, 1, 1), (before.Tiers, before.Gifts, before.Exclusions));
        Assert.True(before.Products > 0);

        await Programs.DeleteAsync(program.Id, program.ConcurrencyStamp!);

        await Assert.ThrowsAnyAsync<EntityNotFoundException>(() => Programs.GetAsync(program.Id));
        Assert.Equal((0, 0, 0, 0), await CountDetailsAsync(program.Id));
    }

    [Fact]
    public async Task T1_230_Delete_rejected_program_removes_it_from_reads_and_search()
    {
        using var author = Principal.Change(await AccountAsync("admin"));
        var draft = await Programs.CreateAsync(Draft("T1-230"));
        var submitted = await Programs.SubmitAsync(draft.Id, Version(draft));
        var pending = Assert.Single(submitted.Approval!.Steps, step => step.Status == PromotionApprovalStatus.Pending);
        using (Principal.Change(await AccountAsync("truongphong")))
            await Programs.RejectAsync(draft.Id, new(submitted.ConcurrencyStamp!, pending.SubmissionNo, pending.Order, "Cần sửa"));
        var rejected = await Programs.GetAsync(draft.Id);
        Assert.Equal(PromotionStatus.Rejected, rejected.Status);

        await Programs.DeleteAsync(rejected.Id, rejected.ConcurrencyStamp!);

        await Assert.ThrowsAnyAsync<EntityNotFoundException>(() => Programs.GetAsync(rejected.Id));
        Assert.Empty((await Programs.GetListAsync(new() { Search = draft.Code })).Items);
    }

    [Fact]
    public async Task T1_234_Open_program_cannot_be_cancelled()
    {
        var program = await Programs.CreateAsync(Draft("T1-234"));
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.CancelAsync(program.Id, Version(program)));
        Assert.Equal(PromotionErrorCodes.PromotionCompletedRequired, error.Code);
        var saved = await Programs.GetAsync(program.Id);
        Assert.Equal((PromotionStatus.Open, 0), (saved.Status, saved.DocStatus));
    }

    [Fact]
    public async Task T1_239_Document_links_all_six_group_products_with_their_base_units()
    {
        var draft = Draft("T1-239");
        draft.RuleTreeJson = Rule(Predicate("PRODUCT_GROUP", "DUG", "BASE"));
        var expected = new List<(Guid ProductId, Guid? UomId)>();
        for (var index = 1; index <= 6; index++)
        {
            var code = $"SP{index:000}";
            var product = Assert.Single(await Lookups.GetProductsAsync(code), x => x.Code == code);
            expected.Add((product.Id!.Value, product.BaseUomId));
        }
        var program = await Programs.CreateAsync(draft);
        var products = await ProductLinksAsync(program.Id);

        Assert.Equal(expected.OrderBy(x => x.ProductId), products.Select(x => (x.ProductId, x.UomId)).OrderBy(x => x.ProductId));
        Assert.Empty(await BundleLinksAsync(program.Id));
    }

    [Fact]
    public async Task T1_240_Line_program_replaces_product_links_when_the_rule_changes()
    {
        var draft = ProductDraft("T1-240", PromotionType.L, Predicate("PRODUCT", "SP001", "THUNG"));
        var created = await Programs.CreateAsync(draft);
        var original = await GiftAsync("SP001", "THUNG");
        var originalLink = Assert.Single(await ProductLinksAsync(created.Id));
        Assert.Equal((original.ProductId, (Guid?)original.UomId), (originalLink.ProductId, originalLink.UomId));

        created.RuleTreeJson = Rule(Predicate("PRODUCT", "SP002", "BASE"));
        await Programs.UpdateAsync(created.Id, created);

        var expected = await GiftAsync("SP002", "LON");
        var product = Assert.Single(await ProductLinksAsync(created.Id));
        Assert.Equal((expected.ProductId, (Guid?)expected.UomId), (product.ProductId, product.UomId));
        Assert.Empty(await BundleLinksAsync(created.Id));
    }

    [Fact]
    public async Task T1_241_Group_program_links_required_products_units_and_quantities()
    {
        var draft = ProductDraft("T1-241", PromotionType.G, new("MUST_HAVE", Values:
            [new(Code: "SP001", Quantity: 2, UomCode: "THUNG"), new(Code: "SP015", Quantity: 3, UomCode: "HOP")]));
        var tea = await GiftAsync("SP001", "THUNG");
        var snack = await GiftAsync("SP015", "HOP");
        var program = await Programs.CreateAsync(draft);
        var bundles = await BundleLinksAsync(program.Id);

        Assert.Equal(2, bundles.Count);
        var teaLink = Assert.Single(bundles, x => x.ProductId == tea.ProductId);
        var snackLink = Assert.Single(bundles, x => x.ProductId == snack.ProductId);
        Assert.Equal(((Guid?)tea.UomId, (decimal?)2), (teaLink.UomId, teaLink.Quantity));
        Assert.Equal(((Guid?)snack.UomId, (decimal?)3), (snackLink.UomId, snackLink.Quantity));
        Assert.Empty(await ProductLinksAsync(program.Id));
    }

    [Fact]
    public async Task T1_242_Changing_line_to_group_moves_its_link_to_the_bundle_table()
    {
        var draft = ProductDraft("T1-242", PromotionType.L, Predicate("PRODUCT", "SP001", "BASE"));
        var program = await Programs.CreateAsync(draft);
        Assert.Single(await ProductLinksAsync(program.Id));
        Assert.Empty(await BundleLinksAsync(program.Id));

        program.PromotionType = PromotionType.G;
        var updated = await Programs.UpdateAsync(program.Id, program);

        Assert.Equal(program.Id, updated.Id);
        Assert.Equal("T1-242", updated.Code);
        Assert.Empty(await ProductLinksAsync(program.Id));
        var expected = await GiftAsync();
        var bundle = Assert.Single(await BundleLinksAsync(program.Id));
        Assert.Equal((expected.ProductId, (Guid?)expected.UomId), (bundle.ProductId, bundle.UomId));
    }

    [Fact]
    public async Task T1_243_Gift_insert_failure_rolls_back_creation_and_all_children()
    {
        var draft = await CompleteDetailDraftAsync("T1-243");
        var before = await CountDetailsAsync();
        await InstallGiftInsertFailureAsync();

        await AssertGiftWriteFailsAsync(() => Programs.CreateAsync(draft));

        Assert.Empty((await Programs.GetListAsync(new() { Search = draft.Code })).Items);
        Assert.Equal(before, await CountDetailsAsync());
    }

    [Fact]
    public async Task T1_244_Gift_insert_failure_rolls_back_replacing_details_and_history()
    {
        var program = await Programs.CreateAsync(await CompleteDetailDraftAsync("T1-244"));
        var oldTier = Assert.Single(program.Breaks);
        var oldTierId = oldTier.Id;
        var oldGift = Assert.Single(oldTier.FreeItems);
        var oldExclusion = Assert.Single(program.ExcludedPromotionIds);
        var oldLinks = (await ProductLinksAsync(program.Id)).OrderBy(x => x.Id).Select(x => (x.Id, x.ProductId, x.UomId)).ToArray();
        Assert.NotEmpty(oldLinks);
        var oldHistory = (await Programs.GetHistoryAsync(program.Id)).Select(x => (x.Id, x.Action)).ToArray();
        await InstallGiftInsertFailureAsync();
        oldTier.Discount = 20_000m;
        oldTier.FreeItems = [await GiftAsync("SP016", "GOI")];

        await AssertGiftWriteFailsAsync(() => Programs.UpdateAsync(program.Id, program));

        var saved = await Programs.GetAsync(program.Id);
        var tier = Assert.Single(saved.Breaks);
        Assert.Equal((oldTierId, 10_000m), (tier.Id, tier.Discount));
        var gift = Assert.Single(tier.FreeItems);
        Assert.Equal((oldGift.Id, oldGift.ProductId, oldGift.UomId, oldGift.Quantity),
            (gift.Id, gift.ProductId, gift.UomId, gift.Quantity));
        Assert.Equal(oldExclusion, Assert.Single(saved.ExcludedPromotionIds));
        Assert.Equal(oldLinks, (await ProductLinksAsync(program.Id)).OrderBy(x => x.Id).Select(x => (x.Id, x.ProductId, x.UomId)));
        Assert.Equal(oldHistory, (await Programs.GetHistoryAsync(program.Id)).Select(x => (x.Id, x.Action)));
        Assert.Equal(program.ConcurrencyStamp, saved.ConcurrencyStamp);
    }

    [Fact]
    public async Task T1_262_Tier_only_edit_advances_stamp_and_rejects_stale_editor()
    {
        var created = await Programs.CreateAsync(Draft("T1-262"));
        var (first, second) = await ReadTwoEditingSessionsAsync(created.Id);
        var stamp = first.ConcurrencyStamp;
        first.Breaks[0].BreakValue = 200_000m;
        PromotionDto updated;
        using (Principal.Change(await AccountAsync("admin")))
            updated = await Programs.UpdateAsync(first.Id, first);
        Assert.NotEqual(stamp, updated.ConcurrencyStamp);

        second.Breaks[0].BreakValue = 300_000m;
        using (Principal.Change(await AccountAsync("truongphong")))
            await Assert.ThrowsAsync<AbpDbConcurrencyException>(() => Programs.UpdateAsync(second.Id, second));

        var saved = await Programs.GetAsync(created.Id);
        Assert.Equal(updated.ConcurrencyStamp, saved.ConcurrencyStamp);
        Assert.Equal(200_000m, Assert.Single(saved.Breaks).BreakValue);
    }

    [Fact]
    public async Task T1_265_Completion_wins_over_an_edit_from_the_old_stamp()
    {
        await GetRequiredService<IPromotionApprovalSetupAppService>().UpdateLevelsAsync(new([]));
        var created = await Programs.CreateAsync(Draft("T1-265"));
        var (first, second) = await ReadTwoEditingSessionsAsync(created.Id);
        PromotionDto completed;
        using (Principal.Change(await AccountAsync("admin")))
            completed = await Programs.CompleteAsync(first.Id, Version(first));

        second.Description = "Mô tả thay đổi từ bản nháp cũ";
        using (Principal.Change(await AccountAsync("truongphong")))
            await Assert.ThrowsAsync<AbpDbConcurrencyException>(() => Programs.UpdateAsync(second.Id, second));

        var saved = await Programs.GetAsync(created.Id);
        Assert.Equal((PromotionStatus.Completed, 1), (saved.Status, saved.DocStatus));
        Assert.Equal(completed.ConcurrencyStamp, saved.ConcurrencyStamp);
        Assert.Equal(first.Description, saved.Description);
        Assert.Equal(Assert.Single(first.Breaks).Id, Assert.Single(saved.Breaks).Id);
    }

    [Theory]
    [InlineData("T1-268", 0)]
    [InlineData("T1-271", 2001)]
    public async Task Invalid_comment_is_rejected_without_creating_comment(string tc, int length)
    {
        var program = await Programs.CreateAsync(Draft(tc));
        var text = length == 0 ? "   " : new string('ộ', length);
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.AddCommentAsync(program.Id, new(text)));
        Assert.Equal(PromotionErrorCodes.PromotionCommentInvalid, error.Code);
        Assert.Empty(await Programs.GetCommentsAsync(program.Id));
    }

    [Theory]
    [InlineData("T1-269", 1999)]
    [InlineData("T1-270", 2000)]
    public async Task Comment_round_trips_without_truncation(string tc, int length)
    {
        var program = await Programs.CreateAsync(Draft(tc));
        var text = new string('ộ', length);
        await Programs.AddCommentAsync(program.Id, new(text));
        Assert.Equal(text, Assert.Single(await Programs.GetCommentsAsync(program.Id)).Text);
    }

    private async Task<(PromotionDto First, PromotionDto Second)> ReadTwoEditingSessionsAsync(Guid id)
    {
        PromotionDto first;
        PromotionDto second;
        using (Principal.Change(await AccountAsync("admin")))
            first = await Programs.GetAsync(id);
        using (Principal.Change(await AccountAsync("truongphong")))
            second = await Programs.GetAsync(id);
        Assert.Equal(first.ConcurrencyStamp, second.ConcurrencyStamp);
        return (first, second);
    }

    private async Task<ClaimsPrincipal> AccountAsync(string username)
    {
        var user = await GetRequiredService<IdentityUserManager>().FindByNameAsync(username);
        Assert.NotNull(user);
        return new(new ClaimsIdentity(
            [new Claim(AbpClaimTypes.UserId, user.Id.ToString()), new Claim(AbpClaimTypes.UserName, user.UserName)], "T1"));
    }

    private static SavePromotionDto ProductDraft(string code, PromotionType type, RuleNode condition)
    {
        var draft = Draft(code);
        draft.PromotionType = type;
        draft.ApplyFor = "P";
        draft.PromoBy = PromoBy.P;
        draft.Breaks[0].Discount = 10;
        draft.RuleTreeJson = Rule(condition);
        return draft;
    }

    private async Task<SavePromotionDto> CompleteDetailDraftAsync(string code)
    {
        var draft = await GiftDraftAsync(code, PromoBy.AQ);
        draft.RuleTreeJson = Rule(Company(), Predicate("PRODUCT_GROUP", "TET", "BASE"));
        draft.ExcludedPromotionIds = [(await FindProgramAsync("TET27-VANG")).Id];
        return draft;
    }

    private Task<List<PromotionProduct>> ProductLinksAsync(Guid id) =>
        WithUnitOfWorkAsync(() => Repo<PromotionProduct>().GetListAsync(x => x.PromotionProgramId == id));

    private Task<List<PromotionProductBundle>> BundleLinksAsync(Guid id) =>
        WithUnitOfWorkAsync(() => Repo<PromotionProductBundle>().GetListAsync(x => x.PromotionProgramId == id));

    private Task<(int Tiers, int Gifts, int Exclusions, int Products)> CountDetailsAsync(Guid? id = null) =>
        WithUnitOfWorkAsync(async () => (
            await Repo<PromotionBreak>().CountAsync(x => id == null || x.PromotionProgramId == id),
            await Repo<PromotionFreeItem>().CountAsync(x => id == null || x.PromotionProgramId == id),
            await Repo<PromotionExclusion>().CountAsync(x => id == null || x.PromotionProgramId == id),
            await Repo<PromotionProduct>().CountAsync(x => id == null || x.PromotionProgramId == id)));

    private Task InstallGiftInsertFailureAsync() => WithUnitOfWorkAsync(async () =>
    {
        var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
        var table = db.Model.FindEntityType(typeof(PromotionFreeItem))!.GetTableName();
        // Each test owns its SQLite database. The trigger aborts the actual gift insert in that database.
        var sql = $"""
            CREATE TRIGGER TcT1RejectGift BEFORE INSERT ON "{table}"
            BEGIN
                SELECT RAISE(ABORT, '{GiftWriteFailure}');
            END;
            """;
        await db.Database.ExecuteSqlRawAsync(sql);
    });

    private async Task AssertGiftWriteFailsAsync(Func<Task> write)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            // The shared test module wraps IUnitOfWorkManager to disable transactions.
            var manager = GetRequiredService<UnitOfWorkManager>();
            using var uow = manager.Begin(new AbpUnitOfWorkOptions { IsTransactional = true }, requiresNew: true);
            var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
            Assert.NotNull(db.Database.CurrentTransaction);
            await write();
            await uow.CompleteAsync();
        });
        var sqlite = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Contains(GiftWriteFailure, sqlite.Message, StringComparison.Ordinal);
    }
}
