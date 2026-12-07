using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public partial class TcT1PromotionTests : AbpDemoEntityFrameworkCoreTestBase
{
    private static readonly DateOnly StartDate = new(2026, 12, 7);
    private IPromotionAppService Programs => GetRequiredService<IPromotionAppService>();
    private IPromotionLookupAppService Lookups => GetRequiredService<IPromotionLookupAppService>();
    private IRepository<TEntity, Guid> Repo<TEntity>() where TEntity : class, IEntity<Guid> =>
        GetRequiredService<IRepository<TEntity, Guid>>();

    internal static SavePromotionDto Draft(string code) => new()
    {
        Code = code,
        Description = "Ưu đãi T1",
        PromotionType = PromotionType.D,
        ApplyFor = "C",
        PromoBy = PromoBy.A,
        BreakBy = BreakBy.A,
        FromDate = StartDate,
        RuleTreeJson = Rule(Company()),
        Breaks = [new() { Description = "Mức cơ sở", BreakValue = 100_000m, Discount = 10_000m }]
    };

    private static RuleNode Company(string code = "NPP1") => Predicate("COMPANY", code);

    private static RuleNode Predicate(string dimension, string code, string? unit = null) =>
        new("PREDICATE", Dimension: dimension, Operator: "IN", UomCode: unit, Values: [new(Code: code)]);

    private static string Rule(params RuleNode[] conditions) => Tree(new("ANY", [new("ALL", conditions)]));

    private static string Tree(RuleNode root) =>
        JsonSerializer.Serialize(new RuleTree("1.0", root), PromotionRules.Json);

    private async Task<PromotionDto> SaveAndReadAsync(SavePromotionDto draft)
    {
        var created = await Programs.CreateAsync(draft);
        return await Programs.GetAsync(created.Id);
    }

    private Task<long> ProgramCountAsync() =>
        WithUnitOfWorkAsync(() => Repo<PromotionProgram>().GetCountAsync());

    private async Task<BusinessException> RejectCreationAsync(SavePromotionDto draft, string code)
    {
        var before = await ProgramCountAsync();
        var exception = await Assert.ThrowsAsync<BusinessException>(() => Programs.CreateAsync(draft));
        Assert.Equal(code, exception.Code);
        Assert.Equal(before, await ProgramCountAsync());
        return exception;
    }

    [Theory]
    [InlineData("T1-003", 31)]
    [InlineData("T1-004", 32)]
    public async Task Code_length_is_preserved(string tc, int length)
    {
        var draft = Draft(tc);
        draft.Code = new string('M', length);
        Assert.Equal(draft.Code, (await SaveAndReadAsync(draft)).Code);
    }

    [Fact]
    public async Task T1_005_Code_over_32_is_rejected()
    {
        var draft = Draft("T1-005");
        draft.Code = new string('M', 33);
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionFields);
    }

    [Theory]
    [InlineData("T1-006", 254)]
    [InlineData("T1-007", 255)]
    public async Task Description_length_is_preserved(string tc, int length)
    {
        var draft = Draft(tc);
        draft.Description = new string('ế', length);
        Assert.Equal(draft.Description, (await SaveAndReadAsync(draft)).Description);
    }

    [Fact]
    public async Task T1_008_Description_over_255_is_rejected()
    {
        var draft = Draft("T1-008");
        draft.Description = new string('ế', 256);
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionFields);
    }

    [Theory]
    [InlineData("T1-009", 63)]
    [InlineData("T1-010", 64)]
    public async Task Exclusivity_code_length_is_preserved(string tc, int length)
    {
        var draft = Draft(tc);
        draft.ExclusivityGroupCode = new string('X', length);
        Assert.Equal(draft.ExclusivityGroupCode, (await SaveAndReadAsync(draft)).ExclusivityGroupCode);
    }

    [Fact]
    public async Task T1_011_Exclusivity_code_over_64_is_rejected()
    {
        var draft = Draft("T1-011");
        draft.ExclusivityGroupCode = new string('X', 65);
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionFields);
    }

    [Theory]
    [InlineData("T1-012", "")]
    [InlineData("T1-013", "   ")]
    public async Task Blank_code_is_rejected(string tc, string code)
    {
        var draft = Draft(tc);
        draft.Code = code;
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionFields);
    }

    [Theory]
    [InlineData("T1-014", "")]
    [InlineData("T1-015", "   ")]
    public async Task Blank_name_is_rejected(string tc, string name)
    {
        var draft = Draft(tc);
        draft.Description = name;
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionFields);
    }

    [Fact]
    public async Task T1_016_Missing_start_date_is_rejected()
    {
        var draft = Draft("T1-016");
        draft.FromDate = default;
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionFields);
    }

    [Fact]
    public async Task T1_017_Normalized_duplicate_leaves_only_the_seeded_program()
    {
        var original = await FindProgramAsync("TET27-COMBO");
        var error = await RejectCreationAsync(Draft(" tet27-combo "), PromotionErrorCodes.PromotionCodeExists);
        Assert.Equal("TET27-COMBO", error.Data["Code"]);
        Assert.Equal(original.Id, (await FindProgramAsync("TET27-COMBO")).Id);
    }

    [Fact]
    public async Task T1_020_End_date_before_start_is_rejected()
    {
        var draft = Draft("T1-020");
        draft.PromoEndDate = true;
        draft.ToDate = StartDate.AddDays(-1);
        await RejectCreationAsync(draft, PromotionErrorCodes.PromotionDates);
    }

    [Theory]
    [InlineData("T1-021", 7)]
    [InlineData("T1-022", 8)]
    public async Task End_date_is_preserved(string tc, int day)
    {
        var draft = Draft(tc);
        draft.PromoEndDate = true;
        draft.ToDate = new DateOnly(2026, 12, day);
        var saved = await SaveAndReadAsync(draft);
        Assert.True(saved.PromoEndDate);
        Assert.Equal(draft.ToDate, saved.ToDate);
    }

    private async Task<PromotionListItemDto> FindProgramAsync(string code) =>
        Assert.Single((await Programs.GetListAsync(new() { Search = code })).Items, row => row.Code == code);

    private static PromotionVersionDto Version(PromotionDto program) => new(program.ConcurrencyStamp!);
}
