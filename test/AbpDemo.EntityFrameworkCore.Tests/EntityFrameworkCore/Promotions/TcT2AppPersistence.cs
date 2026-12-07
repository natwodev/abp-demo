using System;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT2App
{
    [Fact]
    public async Task T2_206_PromotionsPermissionAloneDoesNotAllowSimulation()
    {
        var userId = Guid.NewGuid();
        await GrantAsync(userId, AbpDemoPermissions.Promotions.Default);
        var input = await InputAsync();

        using var principal = UsePrincipal(userId);
        var checker = GetRequiredService<IPermissionChecker>();
        Assert.True(await checker.IsGrantedAsync(AbpDemoPermissions.Promotions.Default));
        Assert.False(await checker.IsGrantedAsync(AbpDemoPermissions.Promotions.Simulate));
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Orders.SimulateAsync(input));
    }

    [Fact]
    public async Task T2_208_SimulationPermissionDoesNotAllowCreatingOrders()
    {
        var userId = Guid.NewGuid();
        await GrantAsync(userId, AbpDemoPermissions.Promotions.Simulate);
        var input = await InputAsync();
        var before = await WithUnitOfWorkAsync(() => Repository<SalesOrder>().GetCountAsync());

        using var principal = UsePrincipal(userId);
        var checker = GetRequiredService<IPermissionChecker>();
        Assert.True(await checker.IsGrantedAsync(AbpDemoPermissions.Promotions.Simulate));
        Assert.False(await checker.IsGrantedAsync(AbpDemoPermissions.SalesOrders.Create));
        Assert.Equal(100_000m, (await Orders.SimulateAsync(input)).SubTotal);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Orders.CreateAsync(input));
        Assert.Equal(before, await WithUnitOfWorkAsync(() => Repository<SalesOrder>().GetCountAsync()));
    }

    [Fact]
    public async Task T2_214_MalformedLegacyRuleStillSavesOrderAndRecordsConfigurationError()
    {
        var tier = await OfferAsync(ruleJson: """{"version":"1.0","root":{"type":"ALL","children":[""");
        var input = await InputAsync();

        using var principal = UsePrincipal(_orderClerkId);
        var created = await Orders.CreateAsync(input);
        var saved = await Orders.GetAsync(created.Header.Id);

        Assert.Equal(SalesOrderStatus.Confirmed, saved.Header.Status);
        Assert.Equal(100_000m, saved.Header.SubTotal);
        Assert.Equal(0m, saved.Header.DiscountTotal);
        Assert.Equal(100_000m, saved.Header.NetTotal);
        var log = await ReadLogAsync(saved.Header.Id);
        using var json = JsonDocument.Parse(log.RawJson);
        var result = Assert.IsType<EngineResult>(
            json.RootElement.GetProperty("result").Deserialize<EngineResult>(PromotionRules.Json));
        var rejection = Assert.Single(result.Rejected, x => x.ProgramId == tier.PromotionProgramId);
        Assert.Equal(PromotionReason.ConfigurationError, rejection.Reason);
    }

    [Fact]
    public async Task T2_215_SavingAnAppliedDiscountWritesApplyLogWithExactDeltas()
    {
        await OfferAsync();
        var input = await InputAsync();

        using var principal = UsePrincipal(_orderClerkId);
        var saved = await Orders.CreateAsync(input);
        var log = await ReadLogAsync(saved.Header.Id);

        Assert.Equal(PromotionChangeType.Apply, log.ChangeType);
        Assert.Equal(10_000m, log.DiscountDelta);
        Assert.Equal(0m, log.FreeItemDelta);
    }

    [Fact]
    public async Task T2_216_SavingWithEveryOfferExpiredWritesNoOpLog()
    {
        var yesterday = OrderDate.AddDays(-1);
        await OfferAsync(from: yesterday, to: yesterday);
        var input = await InputAsync();

        using var principal = UsePrincipal(_orderClerkId);
        var created = await Orders.CreateAsync(input);
        var saved = await Orders.GetAsync(created.Header.Id);
        var log = await ReadLogAsync(saved.Header.Id);

        Assert.Equal(PromotionChangeType.NoOp, log.ChangeType);
        Assert.Equal(0m, log.DiscountDelta);
        Assert.Equal(0m, log.FreeItemDelta);
        Assert.Equal(100_000m, saved.Header.NetTotal);
    }

    private Task<PromotionApplicationLog> ReadLogAsync(Guid orderId) => WithUnitOfWorkAsync(async () =>
        Assert.Single(await Repository<PromotionApplicationLog>().GetListAsync(x => x.SalesOrderId == orderId)));
}
