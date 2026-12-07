using System;
using System.IO;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.Content;
using Volo.Abp.Data;
using Volo.Abp.Security.Claims;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Fact]
    public async Task T3_040_Concurrent_submit_commands_create_only_one_submission()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await DuplicateComboAsync("T3-040");
        var request = Version(draft);
        var actor = Principal.Principal;
        await RunApprovalRaceAsync(actor, actor, service => service.SubmitAsync(draft.Id, request),
            service => service.SubmitAsync(draft.Id, request));

        var saved = await AssertStepsAsync(draft.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        Assert.Equal(1, saved.Approval!.SubmissionNo);
        Assert.Equal(2, saved.Approval.Steps.Count);
        Assert.Single(await Programs.GetHistoryAsync(draft.Id), x => x.Action == PromotionAction.Submitted);
    }

    [Fact]
    public async Task T3_042_Concurrent_final_approvals_record_one_decider()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-042");
        var next = await ApproveAsAsync(submitted, "truongphong");
        var request = Decision(next);
        var director = await GetPrincipalAsync("giamdoc");
        var firstWon = await RunApprovalRaceAsync(Principal.Principal, director,
            service => service.ApproveAsync(next.Id, request), service => service.ApproveAsync(next.Id, request));

        var saved = await AssertStepsAsync(next.Id, PromotionStatus.Completed,
            PromotionApprovalStatus.Approved, PromotionApprovalStatus.Approved);
        var winner = firstWon ? "admin" : "giamdoc";
        Assert.Equal(winner, saved.Approval!.Steps[1].DecidedByName);
        var history = Assert.Single(await Programs.GetHistoryAsync(next.Id),
            x => x.Action == PromotionAction.Approved && x.ApprovalOrder == 2);
        Assert.Equal(winner, history.CreatorName);
    }

    [Fact]
    public async Task T3_043_Concurrent_approve_and_reject_record_only_the_winning_action()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-043");
        var manager = await GetPrincipalAsync("truongphong");
        var request = Decision(submitted);
        const string reason = "Rà soát mức tặng";
        var approved = await RunApprovalRaceAsync(manager, Principal.Principal,
            service => service.ApproveAsync(submitted.Id, request),
            service => service.RejectAsync(submitted.Id, request with { Comment = reason }));

        var saved = approved
            ? await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval, PromotionApprovalStatus.Approved, PromotionApprovalStatus.Pending)
            : await AssertStepsAsync(submitted.Id, PromotionStatus.Rejected, PromotionApprovalStatus.Rejected, PromotionApprovalStatus.Skipped);
        var winner = approved ? "truongphong" : "admin";
        Assert.Equal(winner, saved.Approval!.Steps[0].DecidedByName);
        Assert.Equal(approved ? null : reason, saved.Approval.Steps[0].Comment);
        var action = Assert.Single(await Programs.GetHistoryAsync(submitted.Id),
            x => x.Action is PromotionAction.Approved or PromotionAction.Rejected);
        Assert.Equal(1, action.ApprovalOrder);
        Assert.Equal((approved ? PromotionAction.Approved : PromotionAction.Rejected, winner), (action.Action, action.CreatorName));
    }

    [Fact]
    public async Task T3_149_Concurrent_imports_do_not_create_a_duplicate_code_or_tier()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        const string code = "T3-149";
        await CreateActorAsync("t3-149-importer", null, AbpDemoPermissions.Promotions.Import);
        var second = await GetPrincipalAsync("t3-149-importer");
        using var book = await TemplateAsync(code);
        var payload = WorkbookBytes(book);

        var outcomes = await RunConcurrentlyAsync(Principal.Principal, second, Import, Import);
        var winner = Assert.Single(outcomes, x => x.Result?.ImportedCount == 1);
        Assert.True(winner.Result!.IsValid);
        var loser = Assert.Single(outcomes, x => x.Result?.ImportedCount != 1);
        if (loser.Error is not null)
            Assert.IsType<AbpDbConcurrencyException>(loser.Error);
        else
        {
            Assert.NotNull(loser.Result);
            Assert.Equal(0, loser.Result.ImportedCount);
            AssertWorkbookIssue(loser.Result, ProgramSheet, 4, "Mã chương trình", "Mã đã tồn tại");
        }
        var saved = await FindProgramAsync(code);
        Assert.Single(saved.Breaks);
        Assert.Equal(PromotionStatus.Open, saved.Status);

        async Task<PromotionExcelResultDto> Import(IServiceProvider services)
        {
            using var file = WorkbookFile(payload);
            return await services.GetRequiredService<IPromotionExcelAppService>().ImportAsync(new(file, false));
        }
    }

    [Fact]
    public async Task T3_176_Concurrent_uploads_do_not_exceed_ten_images_or_blobs()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft("T3-176"));
        var before = await BlobCountAsync();
        for (var index = 1; index <= 9; index++)
            await UploadPngAsync(program.Id, $"existing-{index}.png");
        await CreateActorAsync("t3-176-editor", null, AbpDemoPermissions.Promotions.Update);
        var second = await GetPrincipalAsync("t3-176-editor");

        var outcomes = await RunConcurrentlyAsync(Principal.Principal, second,
            services => Upload(services, "red.png", RedPng),
            services => Upload(services, "blue.png", BluePng));
        var winner = Assert.Single(outcomes, x => x.Result is not null).Result!;
        var error = Assert.IsType<BusinessException>(Assert.Single(outcomes, x => x.Error is not null).Error);
        Assert.Equal(PromotionErrorCodes.ImageLimit, error.Code);
        var images = await Images.GetListAsync(program.Id);
        Assert.Equal(10, images.Count);
        Assert.Equal(winner, Assert.Single(images, image => image.SortOrder == 10));
        Assert.Equal(before + 10, await BlobCountAsync());
        foreach (var image in images)
            Assert.Equal(Convert.FromBase64String(image.FileName == "blue.png" ? BluePng : RedPng),
                (await ReadImageAsync(program.Id, image.Id)).Bytes);

        async Task<PromotionImageDto> Upload(IServiceProvider services, string name, string base64)
        {
            using var file = new RemoteStreamContent(
                new MemoryStream(Convert.FromBase64String(base64)), name, "image/png");
            return await services.GetRequiredService<IPromotionImageAppService>().UploadAsync(program.Id, file);
        }
    }

    private async Task<bool> RunApprovalRaceAsync(ClaimsPrincipal first, ClaimsPrincipal second,
        Func<IPromotionAppService, Task<PromotionDto>> firstAction, Func<IPromotionAppService, Task<PromotionDto>> secondAction)
    {
        var results = await RunConcurrentlyAsync(first, second,
            services => firstAction(services.GetRequiredService<IPromotionAppService>()),
            services => secondAction(services.GetRequiredService<IPromotionAppService>()));
        Assert.Single(results, outcome => outcome.Result is not null);
        Assert.IsType<AbpDbConcurrencyException>(Assert.Single(results, outcome => outcome.Error is not null).Error);
        return results[0].Result is not null;
    }

    private async Task<(T? Result, Exception? Error)[]> RunConcurrentlyAsync<T>(ClaimsPrincipal first, ClaimsPrincipal second,
        Func<IServiceProvider, Task<T>> firstAction, Func<IServiceProvider, Task<T>> secondAction) where T : class
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callers = 0;
        return await Task.WhenAll(RunAsync(first, firstAction), RunAsync(second, secondAction));

        async Task<(T?, Exception?)> RunAsync(ClaimsPrincipal actor, Func<IServiceProvider, Task<T>> action)
        {
            await using var scope = ServiceProvider.CreateAsyncScope();
            using var actorContext = scope.ServiceProvider.GetRequiredService<ICurrentPrincipalAccessor>().Change(actor);
            if (Interlocked.Increment(ref callers) == 2)
                ready.SetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            T? result = null;
            var error = await Record.ExceptionAsync(async () => result = await action(scope.ServiceProvider));
            return (result, error);
        }
    }
}
