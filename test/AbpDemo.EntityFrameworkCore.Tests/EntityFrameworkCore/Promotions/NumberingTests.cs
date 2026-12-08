using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Localization;
using AbpDemo.Numbering;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Localization;
using Volo.Abp.Modularity;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public abstract class NumberingTestBase<TModule> : AbpDemoTestBase<TModule> where TModule : IAbpModule
{
    protected static readonly DateOnly December = new(2026, 12, 7);

    protected ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();
    protected IOrderTypeAppService Types => GetRequiredService<IOrderTypeAppService>();
    protected INumberingAppService Numberings => GetRequiredService<INumberingAppService>();

    protected async Task<SalesOrderPreviewInput> InputAsync(string customer = "KH001", DateOnly? date = null, string? type = null)
    {
        var lookups = await Orders.GetEditorLookupsAsync();
        var product = lookups.Products.Single(x => x.Code == "SP001");
        return new()
        {
            Order = new()
            {
                CustomerId = lookups.Customers.Single(x => x.Code == customer).Id!.Value, OrderDate = date ?? December,
                OrderTypeId = type is null ? null : lookups.OrderTypes.Single(x => x.Code == type).Id,
                Lines =
                [
                    new()
                    {
                        ProductId = product.Id!.Value, Quantity = 10,
                        UomId = lookups.Units[product.Id.Value].Single(x => x.Code == "THUNG").Id!.Value
                    }
                ]
            }
        };
    }

    protected async Task<SalesOrderDetailDto> DraftAsync(string customer = "KH001", DateOnly? date = null, string? type = null) =>
        await Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = await InputAsync(customer, date, type) });

    protected async Task<string> NumberAsync(string customer = "KH001", DateOnly? date = null, string? type = null) =>
        (await DraftAsync(customer, date, type)).Header.OrderNo;

    protected async Task<NumberingDto> SequenceAsync(string code) =>
        (await Numberings.GetListAsync(new() { Search = code, MaxResultCount = 100 })).Items.Single(x => x.Code == code);

    /// <summary>Tạo bộ mới và cho loại đơn bán hàng (mặc định) dùng nó.</summary>
    protected async Task<NumberingDto> UseAsync(SaveNumberingDto input)
    {
        var created = await Numberings.CreateAsync(input);
        await AssignAsync("BH", created.Id);
        return created;
    }

    protected async Task AssignAsync(string typeCode, Guid? numbering)
    {
        var type = (await Types.GetListAsync(new() { MaxResultCount = 100 })).Items.Single(x => x.Code == typeCode);
        await Types.UpdateAsync(type.Id, new()
        {
            Code = type.Code, Name = type.Name, ApplyPromotion = type.ApplyPromotion, IsDefault = type.IsDefault,
            IsActive = type.IsActive, NumberingSequenceId = numbering
        });
    }

    protected static SaveNumberingDto Sequence(string template, int digits = 3, NumberingReset reset = NumberingReset.None,
        string code = "THU") => new() { Code = code, Name = "Bộ thử " + code, Template = template, Digits = digits, Reset = reset };

    protected static SaveNumberingDto Copy(NumberingDto x) => new()
    {
        Code = x.Code, Name = x.Name, Template = x.Template, Digits = x.Digits, StartNumber = x.StartNumber, Step = x.Step,
        Reset = x.Reset, PerDistributor = x.PerDistributor, WarningNumber = x.WarningNumber, IsActive = x.IsActive
    };

    protected static async Task<BusinessException> RefusedAsync(string code, Func<Task> call)
    {
        var exception = await Assert.ThrowsAsync<BusinessException>(call);
        Assert.Equal(code, exception.Code);
        return exception;
    }
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class NumberingTests : NumberingTestBase<AbpDemoEntityFrameworkCoreTestModule>
{
    [Fact]
    public async Task The_date_and_distributor_codes_come_from_the_order()
    {
        var created = await UseAsync(Sequence(" {npp}/{yyyy}{mm}{dd}-{yy}/ "));
        Assert.Equal("{NPP}/{YYYY}{MM}{DD}-{YY}/", created.Template);

        Assert.Equal("NPP1/20261207-26/001", await NumberAsync());
        Assert.Equal("NPP2/20270104-27/002", await NumberAsync("KH006", new(2027, 1, 4)));
    }

    [Theory]
    [InlineData(NumberingReset.None, "1,2,3,4,5")]
    [InlineData(NumberingReset.Year, "1,2,3,1,4")]
    [InlineData(NumberingReset.Month, "1,2,3,1,4")]
    [InlineData(NumberingReset.Day, "1,2,1,1,1")]
    public async Task The_run_restarts_with_the_period_of_the_order_date(NumberingReset reset, string expected)
    {
        await UseAsync(Sequence("{YYYY}{MM}{DD}-", reset: reset));
        DateOnly[] dates = [December, December, new(2026, 12, 8), new(2027, 1, 4), new(2026, 12, 31)];

        var numbers = new int[dates.Length];
        for (var i = 0; i < dates.Length; i++)
        {
            var number = await NumberAsync(date: dates[i]);
            Assert.StartsWith($"{dates[i]:yyyyMMdd}-", number);
            numbers[i] = int.Parse(number[^3..]);
        }

        Assert.Equal(expected, string.Join(",", numbers));
    }

    [Fact]
    public async Task Start_number_and_step_shape_the_run()
    {
        var input = Sequence("B-");
        input.StartNumber = 10;
        input.Step = 5;
        await UseAsync(input);

        Assert.Equal("B-010", await NumberAsync());
        Assert.Equal("B-015", await NumberAsync());
    }

    [Fact]
    public async Task Each_distributor_has_its_own_run_when_asked()
    {
        var input = Sequence("{NPP}-");
        input.PerDistributor = true;
        var created = await UseAsync(input);

        Assert.Equal("NPP1-001", await NumberAsync("KH001"));
        Assert.Equal("NPP2-001", await NumberAsync("KH006"));
        Assert.Equal("NPP1-002", await NumberAsync("KH002"));

        var state = await Numberings.GetStateAsync(created.Id);
        Assert.Equal([("NPP1", 2L), ("NPP2", 1L)],
            state.Counters.Select(x => (x.Distributor!.Split(' ')[0], x.LastNumber)));
        Assert.Equal("NPP1-003", (await SequenceAsync("THU")).NextNumber);
    }

    [Fact]
    public async Task The_order_type_picks_the_sequence_and_DH_is_the_fallback()
    {
        var types = (await Types.GetListAsync(new())).Items;
        Assert.Equal(["DH", "MAU"], types.Select(x => x.Numbering));
        var seeded = (await Numberings.GetListAsync(new())).Items;
        Assert.Equal([("DH", "SO-{YY}{MM}-", 5, NumberingReset.Month), ("MAU", "MAU-{YY}{MM}-", 4, NumberingReset.Month)],
            seeded.Select(x => (x.Code, x.Template, x.Digits, x.Reset)));

        Assert.Equal("SO-2612-00001", await NumberAsync());
        Assert.Equal("MAU-2612-0001", await NumberAsync(type: "MAU"));
        await Types.CreateAsync(new() { Code = "KM", Name = "Đơn khuyến mãi" });
        Assert.Equal("SO-2612-00002", await NumberAsync(type: "KM"));
        // Màn «Thử tính khuyến mãi» lưu đơn qua cùng cơ chế.
        Assert.Equal("SO-2612-00003", (await Orders.CreateAsync((await InputAsync()).Order)).Header.OrderNo);

        var kept = await DraftAsync();
        var fallback = Copy(await SequenceAsync("DH"));
        fallback.IsActive = false;
        await Numberings.UpdateAsync((await SequenceAsync("DH")).Id, fallback);
        await RefusedAsync(NumberingErrorCodes.Inactive, async () => await DraftAsync(type: "KM"));
        // Đơn đã có số vẫn sửa được khi bộ đã tắt.
        var again = await Orders.SaveDraftAsync(kept.Header.Id,
            new() { Preview = await InputAsync(), ConcurrencyStamp = kept.ConcurrencyStamp });
        Assert.Equal("SO-2612-00004", again.Header.OrderNo);

        await Numberings.UpdateAsync((await SequenceAsync("DH")).Id, Copy(seeded[0]));
        await AssignAsync("MAU", null);
        Assert.Equal("SO-2612-00005", await NumberAsync(type: "MAU"));
        // Chạy lại dữ liệu mẫu không gán lại điều người dùng đã đổi.
        await GetRequiredService<IDataSeeder>().SeedAsync();
        Assert.Null((await Types.GetListAsync(new() { Search = "MAU" })).Items.Single().NumberingSequenceId);
    }

    [Fact]
    public async Task A_number_is_given_once_and_a_copy_gets_a_new_one()
    {
        var draft = await DraftAsync();
        Assert.Equal("SO-2612-00001", draft.Header.OrderNo);

        var input = await InputAsync(date: new(2027, 1, 4), type: "MAU");
        var changed = await Orders.SaveDraftAsync(draft.Header.Id,
            new() { Preview = input, ConcurrencyStamp = draft.ConcurrencyStamp });
        Assert.Equal("SO-2612-00001", changed.Header.OrderNo);
        var preview = await Orders.PreviewAsync(input);
        var confirmed = (await Orders.ConfirmOrderAsync(draft.Header.Id,
            new() { Preview = input, ConcurrencyStamp = changed.ConcurrencyStamp, ReviewToken = preview.ReviewToken })).Order!;
        Assert.Equal("SO-2612-00001", confirmed.Header.OrderNo);

        var copyId = Guid.NewGuid();
        var copy = await Orders.DuplicateAsync(draft.Header.Id, copyId);
        Assert.Equal("MAU-2701-0001", copy.Header.OrderNo);
        // Gọi lại với cùng mã bản sao không đốt thêm số.
        Assert.Equal("MAU-2701-0001", (await Orders.DuplicateAsync(draft.Header.Id, copyId)).Header.OrderNo);

        var direct = await Orders.ConfirmOrderAsync(Guid.NewGuid(),
            new() { Preview = input, ReviewToken = preview.ReviewToken });
        Assert.Equal("MAU-2701-0002", direct.Order!.Header.OrderNo);
    }

    [Fact]
    public async Task The_warning_number_only_warns_and_the_end_of_the_range_blocks()
    {
        using var culture = CultureHelper.Use("vi");
        var input = Sequence("C-");
        input.StartNumber = 997;
        input.WarningNumber = 998;
        var created = await UseAsync(input);

        var first = await DraftAsync();
        Assert.Equal(("C-997", null), (first.Header.OrderNo, first.NumberingWarning));
        Assert.True((await SequenceAsync("THU")).NearlyExhausted);
        var second = await DraftAsync();
        Assert.Equal("C-998", second.Header.OrderNo);
        Assert.Contains("sắp hết số", second.NumberingWarning);
        Assert.Contains("Bộ thử THU", second.NumberingWarning);
        var last = await Orders.CreateAsync((await InputAsync()).Order);
        Assert.Equal("C-999", last.Header.OrderNo);
        Assert.NotNull(last.NumberingWarning);

        var refused = await RefusedAsync(NumberingErrorCodes.Exhausted, async () => await DraftAsync());
        Assert.Equal(999L, refused.Data["Max"]);
        Assert.Equal(999, Assert.Single((await Numberings.GetStateAsync(created.Id)).Counters).LastNumber);
        Assert.Null((await SequenceAsync("THU")).NextNumber);
        Assert.Equal(3, (await Orders.GetListAsync(new())).TotalCount);
    }

    [Fact]
    public async Task Numbers_already_used_by_orders_are_skipped_up_to_fifty_times()
    {
        await TakeAsync(1, 3);
        Assert.Equal("SO-2612-00004", await NumberAsync());

        await TakeAsync(5, 54);
        Assert.Equal("SO-2612-00055", await NumberAsync());

        await TakeAsync(56, 106);
        var refused = await RefusedAsync(NumberingErrorCodes.Collision, async () => await DraftAsync());
        Assert.Equal(NumberingFormat.MaxSkips, refused.Data["Max"]);
    }

    [Theory]
    [InlineData("{ABC}-", 5, NumberingReset.None, false, NumberingErrorCodes.TemplateToken)]
    [InlineData("SO {YY}", 5, NumberingReset.None, false, NumberingErrorCodes.TemplateCharacter)]
    [InlineData("SỐ-", 5, NumberingReset.None, false, NumberingErrorCodes.TemplateCharacter)]
    [InlineData("SO-{YY", 5, NumberingReset.None, false, NumberingErrorCodes.TemplateCharacter)]
    [InlineData("SO-", 2, NumberingReset.None, false, NumberingErrorCodes.Digits)]
    [InlineData("SO-", 11, NumberingReset.None, false, NumberingErrorCodes.Digits)]
    [InlineData("SO-{MM}-", 5, NumberingReset.Year, false, NumberingErrorCodes.YearRequired)]
    [InlineData("SO-{YY}-", 5, NumberingReset.Month, false, NumberingErrorCodes.MonthRequired)]
    [InlineData("SO-{MM}-", 5, NumberingReset.Month, false, NumberingErrorCodes.MonthRequired)]
    [InlineData("SO-{YY}{MM}-", 5, NumberingReset.Day, false, NumberingErrorCodes.DayRequired)]
    [InlineData("SO-", 5, NumberingReset.None, true, NumberingErrorCodes.DistributorRequired)]
    [InlineData("{NPP}{NPP}{NPP}{NPP}", 5, NumberingReset.None, false, NumberingErrorCodes.TooLong)]
    public async Task Wrong_settings_are_refused_with_the_reason(string template, int digits, NumberingReset reset,
        bool perDistributor, string code)
    {
        var input = Sequence(template, digits, reset);
        input.PerDistributor = perDistributor;

        await RefusedAsync(code, () => Numberings.CreateAsync(input));
    }

    [Fact]
    public async Task Numbers_out_of_range_and_duplicate_codes_are_refused_and_every_reason_is_translated()
    {
        foreach (var (change, code) in new (Action<SaveNumberingDto>, string)[]
        {
            (x => x.StartNumber = 0, NumberingErrorCodes.Range), (x => x.StartNumber = 1000, NumberingErrorCodes.Range),
            (x => x.Step = 0, NumberingErrorCodes.Range), (x => x.WarningNumber = 0, NumberingErrorCodes.WarningRange),
            (x => x.WarningNumber = 1000, NumberingErrorCodes.WarningRange),
            (x => x.Template = new string('A', 65), NumberingErrorCodes.TemplateLength),
            (x => x.Code = " dh ", CatalogErrorCodes.CodeExists), (x => x.Name = " ", CatalogErrorCodes.Fields)
        })
        {
            var input = Sequence("X-");
            change(input);
            await RefusedAsync(code, () => Numberings.CreateAsync(input));
        }

        var localizer = GetRequiredService<IStringLocalizer<AbpDemoResource>>();
        var codes = typeof(NumberingErrorCodes).GetFields().Select(x => (string)x.GetRawConstantValue()!)
            .Where(x => x != NumberingErrorCodes.Prefix).ToList();
        foreach (var language in new[] { "vi", "en" })
        {
            using var culture = CultureHelper.Use(language);
            Assert.All(codes, x => Assert.False(localizer[x].ResourceNotFound, language + " " + x));
        }
    }

    [Fact]
    public async Task A_used_or_chosen_sequence_cannot_be_deleted_but_can_be_turned_off()
    {
        using var culture = CultureHelper.Use("vi");
        var fallback = await SequenceAsync("DH");
        await RefusedAsync(NumberingErrorCodes.DefaultLocked, () => Numberings.DeleteAsync(fallback.Id));
        var renamed = Copy(fallback);
        renamed.Code = "DH2";
        await RefusedAsync(NumberingErrorCodes.DefaultLocked, () => Numberings.UpdateAsync(fallback.Id, renamed));

        var chosen = await SequenceAsync("MAU");
        var usage = await RefusedAsync(CatalogErrorCodes.InUse, () => Numberings.DeleteAsync(chosen.Id));
        Assert.Equal("1 loại đơn hàng", usage.Data["Usage"]);

        var used = await UseAsync(Sequence("U-"));
        await NumberAsync();
        await AssignAsync("BH", null);
        usage = await RefusedAsync(CatalogErrorCodes.InUse, () => Numberings.DeleteAsync(used.Id));
        Assert.Equal("1 kỳ đã cấp số", usage.Data["Usage"]);
        var off = Copy(await SequenceAsync("THU"));
        off.IsActive = false;
        Assert.False((await Numberings.UpdateAsync(used.Id, off)).IsActive);
        await RefusedAsync(NumberingErrorCodes.Inactive, () => AssignAsync("BH", used.Id));

        var spare = await Numberings.CreateAsync(Sequence("S-", code: "TRONG"));
        await Numberings.DeleteAsync(spare.Id);
        Assert.Equal(3, (await Numberings.GetListAsync(new())).TotalCount);
    }

    [Fact]
    public async Task Orders_that_skip_promotions_do_not_count_as_a_previous_order()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var programs = GetRequiredService<IRepository<PromotionProgram, Guid>>();
            var program = await programs.GetAsync(x => x.Code == "TET27-VANG");
            program.FirstOrderByCustomer = true;
            await programs.UpdateAsync(program);
        });
        var sale = await InputAsync();
        var sample = await InputAsync(type: "MAU");
        Assert.Contains((await Orders.PreviewAsync(sale)).Simulation.Applied, x => x.Code == "TET27-VANG");

        await Orders.CreateAsync(sample.Order);
        Assert.Contains((await Orders.PreviewAsync(sale)).Simulation.Applied, x => x.Code == "TET27-VANG");

        // Đổi cách tính của loại đơn về sau không biến đơn mẫu cũ thành «đơn trước đó».
        var type = (await Types.GetListAsync(new() { Search = "MAU" })).Items.Single();
        await Types.UpdateAsync(type.Id, new()
        {
            Code = type.Code, Name = type.Name, ApplyPromotion = true, NumberingSequenceId = type.NumberingSequenceId
        });
        Assert.Contains((await Orders.PreviewAsync(sale)).Simulation.Applied, x => x.Code == "TET27-VANG");

        await Orders.CreateAsync(sale.Order);
        var later = (await Orders.PreviewAsync(sale)).Simulation;
        Assert.Equal(PromotionReason.NotFirstOrder, Assert.Single(later.Rejected, x => x.Code == "TET27-VANG").Reason);
    }

    [Fact]
    public async Task A_time_window_sent_with_seconds_is_saved_and_applied()
    {
        var promotions = GetRequiredService<IPromotionAppService>();
        var rule = JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, new("ANY",
        [
            new RuleNode("ALL", [new RuleNode("PREDICATE", Dimension: "TIME_OF_DAY", Operator: "IN",
                Values: [new(Code: "08:30:00"), new(Code: "17:00:00")])])
        ])), PromotionRules.Json);
        var check = await promotions.ValidateRuleAsync(new(PromotionType.D, rule));
        Assert.True(check.IsValid, string.Join(" ", check.Issues.Select(x => x.Message)));
        Assert.False((await promotions.ValidateRuleAsync(new(PromotionType.D, rule.Replace("08:30:00", "08:30:15")))).IsValid);
        Assert.Equal("08:30", PromotionRules.NormalizeTime("08:30:00"));
        Assert.Equal("8h30", PromotionRules.NormalizeTime("8h30"));

        var program = await promotions.CreateAsync(new()
        {
            Code = "GIO-VANG", Description = "Khung giờ vàng", PromotionType = PromotionType.D, FromDate = December,
            RuleTreeJson = rule, Breaks = [new() { Description = "Giảm", BreakValue = 1, Discount = 1000 }]
        });
        var input = (await InputAsync()).Order;
        input.IncludeOpen = true;
        input.OrderTime = new(9, 0);
        Assert.Contains((await Orders.SimulateAsync(input)).Applied, x => x.ProgramId == program.Id);
        input.OrderTime = new(18, 0);
        Assert.DoesNotContain((await Orders.SimulateAsync(input)).Applied, x => x.ProgramId == program.Id);
    }

    // Đơn có sẵn mang đúng những số mà bộ DH sắp sinh ra.
    private Task TakeAsync(int from, int to) => WithUnitOfWorkAsync(async () =>
    {
        var customer = await GetRequiredService<IRepository<Customer, Guid>>().GetAsync(x => x.Code == "KH001");
        var orders = GetRequiredService<IRepository<SalesOrder, Guid>>();
        for (var number = from; number <= to; number++)
            await orders.InsertAsync(new(Guid.NewGuid())
            {
                OrderNo = $"SO-2612-{number:D5}", CustomerId = customer.Id, CompanyId = customer.CompanyId,
                OrderDate = December, Status = SalesOrderStatus.Draft
            });
    });
}

/// <summary>Bài này cần giao dịch thật nên dùng cùng cấu hình với các bài giao dịch của đơn hàng.</summary>
[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class NumberingTransactionTests : NumberingTestBase<TcT4SerializableTestModule>
{
    [Fact]
    public async Task A_save_that_fails_returns_the_number()
    {
        Assert.Equal("SO-2612-00001", await NumberAsync());
        await SqlAsync("""
            CREATE TRIGGER numbering_fail_lines BEFORE INSERT ON "AppSalesOrderLine"
            BEGIN
                SELECT RAISE(ABORT, 'controlled line write failure');
            END;
            """);

        var failure = await Assert.ThrowsAnyAsync<Exception>(async () => await DraftAsync());
        Assert.Contains("controlled line write failure", failure.ToString());
        await Assert.ThrowsAnyAsync<Exception>(async () => await Orders.CreateAsync((await InputAsync()).Order));
        await SqlAsync("DROP TRIGGER numbering_fail_lines;");

        Assert.Equal("SO-2612-00002", await NumberAsync());
        Assert.Equal(2, (await Orders.GetListAsync(new())).TotalCount);
    }

    private Task SqlAsync(string sql) => WithUnitOfWorkAsync(async () =>
    {
        var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
        await db.Database.ExecuteSqlRawAsync(sql);
    });
}
