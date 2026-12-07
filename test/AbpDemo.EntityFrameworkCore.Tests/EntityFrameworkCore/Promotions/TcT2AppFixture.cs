using System;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Security.Claims;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[DependsOn(typeof(AbpDemoEntityFrameworkCoreTestModule))]
public class TcT2AppTestModule : AbpModule
{
    public override void PostConfigureServices(ServiceConfigurationContext context)
    {
        // The shared test module replaces these registrations with always-allow services.
        context.Services.Replace(ServiceDescriptor.Transient<IAuthorizationService, AbpAuthorizationService>());
        context.Services.Replace(ServiceDescriptor.Transient<IAbpAuthorizationService, AbpAuthorizationService>());
        context.Services.Replace(ServiceDescriptor.Transient<IMethodInvocationAuthorizationService, MethodInvocationAuthorizationService>());
        context.Services.Replace(ServiceDescriptor.Transient<IPermissionChecker, PermissionChecker>());
    }
}

public partial class TcT2App : AbpDemoTestBase<TcT2AppTestModule>, IAsyncLifetime
{
    private static readonly DateOnly OrderDate = new(2026, 12, 7);
    private static readonly DateOnly BoundaryDate = new(2027, 2, 20);
    private readonly Guid _orderClerkId = Guid.NewGuid();

    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();
    private IRepository<TEntity, Guid> Repository<TEntity>() where TEntity : class, IEntity<Guid> =>
        GetRequiredService<IRepository<TEntity, Guid>>();

    public async Task InitializeAsync()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            // Keep the seed catalog and its relationships. Each case supplies its own offers.
            var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
            await db.Set<PromotionExclusion>().ExecuteDeleteAsync();
            await db.Set<PromotionFreeItem>().ExecuteDeleteAsync();
            await db.Set<PromotionProgram>().ExecuteDeleteAsync();
        });
        await GrantAsync(_orderClerkId, AbpDemoPermissions.Promotions.Default, AbpDemoPermissions.Promotions.Simulate,
            AbpDemoPermissions.SalesOrders.Default, AbpDemoPermissions.SalesOrders.Create);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task GrantAsync(Guid userId, params string[] permissions) => WithUnitOfWorkAsync(async () =>
    {
        var manager = GetRequiredService<IPermissionManager>();
        foreach (var permission in permissions)
            await manager.SetForUserAsync(userId, permission, true);
    });

    private IDisposable UsePrincipal(Guid userId, string username = "t2-tester") =>
        GetRequiredService<ICurrentPrincipalAccessor>().Change(new ClaimsPrincipal(new ClaimsIdentity(
            [new(AbpClaimTypes.UserId, userId.ToString()), new(AbpClaimTypes.UserName, username)],
            "T2 tests", AbpClaimTypes.UserName, AbpClaimTypes.Role)));

    private Task<Customer> CustomerAsync(string code) => Repository<Customer>().GetAsync(x => x.Code == code);

    private Task<SalesOrderInput> InputAsync(string customer = "KH001", DateOnly? date = null,
        decimal quantity = 1m, decimal price = 100_000m) => WithUnitOfWorkAsync(async () => new SalesOrderInput
    {
        CustomerId = (await CustomerAsync(customer)).Id,
        OrderDate = date ?? OrderDate,
        Lines = [await LineAsync("SP001", quantity, price)]
    });

    private async Task<SalesOrderLineInput> LineAsync(string code, decimal quantity, decimal price)
    {
        var product = await Repository<Product>().GetAsync(x => x.Code == code);
        return new()
        {
            ProductId = product.Id, UomId = product.BaseUomId, Quantity = quantity, UnitPrice = price
        };
    }

    private Task<PromotionBreak> OfferAsync(string code = "T2-OFFER", bool firstCustomerOrder = false,
        bool firstProgramUse = false, string? ruleJson = null, PromotionType type = PromotionType.D,
        PromoBy promoBy = PromoBy.A, BreakBy breakBy = BreakBy.A, decimal threshold = 50_000m,
        decimal discount = 10_000m, DateOnly? from = null, DateOnly? to = null)
    {
        return WithUnitOfWorkAsync(async () =>
        {
            var program = new PromotionProgram(Guid.NewGuid())
            {
                Code = code, Description = code, PromotionType = type, PromoBy = promoBy, BreakBy = breakBy,
                FromDate = from ?? OrderDate, ToDate = to ?? OrderDate.AddDays(31), PromoEndDate = true,
                SelectionMode = SelectionMode.Stack, FirstOrderByCustomer = firstCustomerOrder,
                FirstOrderByPromoProgram = firstProgramUse
            };
            program.Complete();
            await Repository<PromotionProgram>().InsertAsync(program);
            if (ruleJson is not null)
            {
                var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
                db.Entry(program).Property(x => x.RuleTreeJson).CurrentValue = ruleJson;
            }

            var tier = new PromotionBreak(Guid.NewGuid())
            {
                PromotionProgramId = program.Id, Idx = 1, Description = "Mức 1", BreakValue = threshold,
                Discount = discount
            };
            return await Repository<PromotionBreak>().InsertAsync(tier);
        });
    }

    private static string Rule(string dimension, string code, string? uom = null) =>
        JsonSerializer.Serialize(new RuleTree(PromotionRules.Version,
            new RuleNode("PREDICATE", Dimension: dimension, Operator: "IN", UomCode: uom,
                Values: [new(Code: code)])), PromotionRules.Json);

    private async Task<PromotionSimulationDto> SimulateAsync(SalesOrderInput input, string username = "t2-tester")
    {
        using var principal = UsePrincipal(_orderClerkId, username);
        return await Orders.SimulateAsync(input);
    }

    private static void AssertApplied(PromotionSimulationDto result, PromotionBreak tier)
    {
        var award = Assert.Single(Assert.Single(result.Applied, x => x.ProgramId == tier.PromotionProgramId).Awards);
        Assert.Equal(10_000m, award.Discount);
        Assert.Equal(10_000m, result.DiscountTotal);
    }

    private static void AssertRejected(PromotionSimulationDto result, PromotionBreak tier, PromotionReason reason)
    {
        Assert.DoesNotContain(result.Applied, x => x.ProgramId == tier.PromotionProgramId);
        Assert.Equal(reason, Assert.Single(result.Rejected, x => x.ProgramId == tier.PromotionProgramId).Reason);
    }
}
