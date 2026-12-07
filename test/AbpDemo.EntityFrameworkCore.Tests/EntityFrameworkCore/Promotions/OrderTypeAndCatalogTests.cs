using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Localization;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class OrderTypeAndCatalogTests : AbpDemoEntityFrameworkCoreTestBase
{
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();
    private IOrderTypeAppService Types => GetRequiredService<IOrderTypeAppService>();
    private IDistributorAppService Distributors => GetRequiredService<IDistributorAppService>();
    private ICustomerAppService Customers => GetRequiredService<ICustomerAppService>();

    [Fact]
    public async Task An_order_without_type_or_distributor_takes_the_default_type_and_the_distributor_of_the_customer()
    {
        await GetRequiredService<IDataSeeder>().SeedAsync();
        var types = (await Types.GetListAsync(new())).Items;
        Assert.Equal(["BH", "MAU"], types.Select(x => x.Code));
        var sale = Assert.Single(types, x => x.IsDefault);
        Assert.Equal(("BH", "Đơn bán hàng", true, true), (sale.Code, sale.Name, sale.ApplyPromotion, sale.IsActive));
        Assert.False(types.Single(x => x.Code == "MAU").ApplyPromotion);

        var lookups = await Orders.GetEditorLookupsAsync();
        Assert.Equal(2, lookups.OrderTypes.Count);
        Assert.Equal(3, lookups.Companies.Count);
        var distributor = lookups.Companies.Single(x => x.Code == "NPP1");
        Assert.Equal(distributor.Id, lookups.Customers.Single(x => x.Code == "KH001").ParentId);

        var input = await InputAsync();
        Assert.Null(input.Order.OrderTypeId);
        Assert.Null(input.Order.CompanyId);
        var saved = await Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = input });
        Assert.Equal(sale.Id, saved.OrderTypeId);
        Assert.Equal(distributor.Id, saved.CompanyId);
        Assert.False(saved.PromotionSkipped);
        var row = Assert.Single((await Orders.GetListAsync(new())).Items);
        Assert.Equal(("Đơn bán hàng", distributor.Name), (row.OrderType, row.Company));
    }

    [Fact]
    public async Task A_type_without_promotions_gives_no_discount_or_gift_and_charges_no_budget()
    {
        var sample = (await Types.GetListAsync(new() { Search = "mau" })).Items.Single();
        var input = await InputAsync();
        var promoted = await Orders.PreviewAsync(input);
        Assert.True(promoted.Simulation.DiscountTotal > 0);
        Assert.Contains(promoted.Simulation.Lines, x => x.IsFreeItem);
        var initial = await UsageAsync();

        input.Order.OrderTypeId = sample.Id;
        // Lựa chọn quà còn sót lại từ loại đơn trước không được chặn việc xác nhận.
        input.GiftSelections = [new(Guid.NewGuid(), null, [Guid.NewGuid()])];
        var preview = await Orders.PreviewAsync(input);
        Assert.Equal(0, preview.Simulation.DiscountTotal);
        Assert.Equal(preview.Simulation.SubTotal, preview.Simulation.NetTotal);
        Assert.DoesNotContain(preview.Simulation.Lines, x => x.IsFreeItem);
        Assert.Empty(preview.Simulation.Applied);
        Assert.Empty(preview.Simulation.Rejected);
        Assert.Empty(preview.GiftGroups);
        Assert.Empty(preview.Suggestions);
        Assert.Equal(0, (await Orders.SimulateAsync(input.Order)).DiscountTotal);

        var id = Guid.NewGuid();
        var draft = await Orders.SaveDraftAsync(id, new() { Preview = input });
        Assert.True(draft.PromotionSkipped);
        Assert.Equal(0, draft.Header.DiscountTotal);
        var confirmed = (await Orders.ConfirmOrderAsync(id,
            new() { Preview = input, ConcurrencyStamp = draft.ConcurrencyStamp, ReviewToken = preview.ReviewToken })).Order!;
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Header.Status);
        Assert.True(confirmed.PromotionSkipped);
        Assert.Empty(confirmed.Discounts);
        Assert.DoesNotContain(confirmed.Lines, x => x.IsFreeItem);
        var created = await Orders.CreateAsync(input.Order);
        Assert.Equal(0, created.Header.DiscountTotal);
        Assert.Empty(created.Discounts);
        Assert.Equal(initial, await UsageAsync());

        // Đổi cách tính của loại đơn về sau không viết lại lịch sử của đơn đã xác nhận.
        await Types.UpdateAsync(sample.Id, new() { Code = sample.Code, Name = sample.Name, ApplyPromotion = true });
        Assert.True((await Orders.GetAsync(id)).PromotionSkipped);

        input.Order.OrderTypeId = null;
        input.GiftSelections = [];
        var normal = await Orders.CreateAsync(input.Order);
        Assert.Equal(promoted.Simulation.DiscountTotal, normal.Header.DiscountTotal);
        Assert.False(normal.PromotionSkipped);
        Assert.True(await UsageAsync() > initial);
    }

    [Fact]
    public async Task A_distributor_other_than_the_customers_is_refused()
    {
        var input = await InputAsync();
        input.Order.CompanyId = (await Orders.GetEditorLookupsAsync()).Companies.Single(x => x.Code == "NPP2").Id;
        var write = new SalesOrderWriteInput { Preview = input };
        foreach (var call in new Func<Task>[]
        {
            () => Orders.PreviewAsync(input), () => Orders.SaveDraftAsync(Guid.NewGuid(), write),
            () => Orders.ConfirmOrderAsync(Guid.NewGuid(), write), () => Orders.CreateAsync(input.Order),
            () => Orders.SimulateAsync(input.Order)
        })
            await RefusedAsync(PromotionErrorCodes.OrderCompanyMismatch, call);
        Assert.Equal(0, (await Orders.GetListAsync(new())).TotalCount);

        input.Order.CompanyId = null;
        input.Order.OrderTypeId = Guid.NewGuid();
        await RefusedAsync(PromotionErrorCodes.OrderTypeInvalid, () => Orders.PreviewAsync(input));
    }

    [Fact]
    public async Task An_inactive_type_cannot_start_or_confirm_an_order()
    {
        var sample = (await Types.GetListAsync(new() { Search = "MAU" })).Items.Single();
        var input = await InputAsync();
        input.Order.OrderTypeId = sample.Id;
        var id = Guid.NewGuid();
        var draft = await Orders.SaveDraftAsync(id, new() { Preview = input });
        await Types.UpdateAsync(sample.Id, new() { Code = "MAU", Name = sample.Name, ApplyPromotion = false, IsActive = false });

        var preview = await Orders.PreviewAsync(input);
        input.Order.Note = "Vẫn sửa được ghi chú";
        var kept = await Orders.SaveDraftAsync(id, new() { Preview = input, ConcurrencyStamp = draft.ConcurrencyStamp });
        await RefusedAsync(PromotionErrorCodes.OrderTypeInactive, () => Orders.ConfirmOrderAsync(id,
            new() { Preview = input, ConcurrencyStamp = kept.ConcurrencyStamp, ReviewToken = preview.ReviewToken }));
        await RefusedAsync(PromotionErrorCodes.OrderTypeInactive,
            () => Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = input }));
        await RefusedAsync(PromotionErrorCodes.OrderTypeInactive, () => Orders.CreateAsync(input.Order));
        Assert.Equal(SalesOrderStatus.Draft, (await Orders.GetAsync(id)).Header.Status);

        // Nhân bản đơn mang loại đã ngừng thì bản mới lấy loại mặc định.
        var copy = await Orders.DuplicateAsync(id, Guid.NewGuid());
        Assert.Equal("Đơn bán hàng", copy.Header.OrderType);
    }

    [Fact]
    public async Task Exactly_one_active_order_type_stays_the_default()
    {
        var types = (await Types.GetListAsync(new())).Items;
        var sale = types.Single(x => x.Code == "BH");
        var sample = types.Single(x => x.Code == "MAU");

        await RefusedAsync(CatalogErrorCodes.DefaultTypeRequired,
            () => Types.UpdateAsync(sale.Id, new() { Code = "BH", Name = sale.Name }));
        await RefusedAsync(CatalogErrorCodes.DefaultTypeInactive,
            () => Types.UpdateAsync(sale.Id, new() { Code = "BH", Name = sale.Name, IsDefault = true, IsActive = false }));
        await RefusedAsync(CatalogErrorCodes.DefaultTypeDelete, () => Types.DeleteAsync(sale.Id));
        await RefusedAsync(CatalogErrorCodes.DefaultTypeInactive,
            () => Types.CreateAsync(new() { Code = "KM", Name = "Đơn khuyến mãi", IsDefault = true, IsActive = false }));

        await Types.UpdateAsync(sample.Id, new() { Code = "MAU", Name = sample.Name, ApplyPromotion = false, IsDefault = true });
        Assert.Equal("MAU", Assert.Single((await Types.GetListAsync(new())).Items, x => x.IsDefault).Code);
        // Đơn không ghi loại lấy loại mặc định mới, còn màn thử tính khuyến mãi vẫn tính như trước.
        var input = await InputAsync();
        Assert.Equal(0, (await Orders.PreviewAsync(input)).Simulation.DiscountTotal);
        Assert.True((await Orders.SimulateAsync(input.Order)).DiscountTotal > 0);

        await Types.CreateAsync(new() { Code = "km", Name = "Đơn khuyến mãi", IsDefault = true });
        Assert.Equal("KM", Assert.Single((await Types.GetListAsync(new())).Items, x => x.IsDefault).Code);
        await Types.DeleteAsync(sample.Id);
        Assert.Equal(2, (await Types.GetListAsync(new())).TotalCount);
    }

    [Fact]
    public async Task Duplicate_codes_are_refused_in_every_catalog()
    {
        await RefusedAsync(CatalogErrorCodes.CodeExists, () => Types.CreateAsync(new() { Code = " bh ", Name = "Trùng" }));
        await RefusedAsync(CatalogErrorCodes.CodeExists, () => Distributors.CreateAsync(new() { Code = "npp1", Name = "Trùng" }));
        var customer = await NewCustomerAsync();
        customer.Code = "kh001";
        await RefusedAsync(CatalogErrorCodes.CodeExists, () => Customers.CreateAsync(customer));

        var second = (await Distributors.GetListAsync(new() { Search = "NPP2" })).Items.Single();
        await RefusedAsync(CatalogErrorCodes.CodeExists,
            () => Distributors.UpdateAsync(second.Id, new() { Code = "NPP1", Name = second.Name }));
        // Sửa mà giữ nguyên mã của chính nó thì không tính là trùng.
        Assert.Equal("Tên mới", (await Distributors.UpdateAsync(second.Id,
            new() { Code = "NPP2", Name = "Tên mới", TerritoryId = second.TerritoryId })).Name);
        await RefusedAsync(CatalogErrorCodes.Fields, () => Distributors.CreateAsync(new() { Code = " ", Name = "Thiếu mã" }));
    }

    [Fact]
    public async Task Deleting_something_in_use_is_refused_and_says_where()
    {
        using var culture = CultureHelper.Use("vi");
        var sample = (await Types.GetListAsync(new() { Search = "MAU" })).Items.Single();
        var input = await InputAsync();
        input.Order.OrderTypeId = sample.Id;
        await Orders.SaveDraftAsync(Guid.NewGuid(), new() { Preview = input });

        Assert.Contains("1 đơn hàng", await InUseAsync(() => Types.DeleteAsync(sample.Id)));
        Assert.Contains("1 đơn hàng", await InUseAsync(() => Customers.DeleteAsync(input.Order.CustomerId)));
        var first = (await Distributors.GetListAsync(new() { Search = "NPP1" })).Items.Single();
        var usage = await InUseAsync(() => Distributors.DeleteAsync(first.Id));
        foreach (var part in new[] { "khách hàng", "nhân viên bán", "kho", "1 đơn hàng", "phân bổ ngân sách" })
            Assert.Contains(part, usage);

        var spare = await Distributors.CreateAsync(new() { Code = "NPP9", Name = "Nhà phân phối thử" });
        var preset = Guid.NewGuid();
        await WithUnitOfWorkAsync(() => GetRequiredService<IRepository<PromotionPredicatePreset, Guid>>().InsertAsync(new(preset)
        {
            Name = "Theo nhà phân phối thử", PromotionType = PromotionType.D,
            RuleTreeJson = JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, new("ANY",
            [
                new RuleNode("ALL", [new RuleNode("PREDICATE", Dimension: "COMPANY", Operator: "IN",
                    Values: [new(Id: spare.Id.ToString(), Code: spare.Code)])])
            ])), PromotionRules.Json)
        }));
        Assert.Contains("mẫu điều kiện", await InUseAsync(() => Distributors.DeleteAsync(spare.Id)));
        await WithUnitOfWorkAsync(() => GetRequiredService<IRepository<PromotionPredicatePreset, Guid>>().DeleteAsync(preset));
        await Distributors.DeleteAsync(spare.Id);

        // Khách chưa có đơn (dù đang thuộc nhóm khách) xoá được, và chạy lại dữ liệu mẫu không tạo lại.
        var unused = (await Customers.GetListAsync(new() { Search = "KH011" })).Items.Single();
        await Customers.DeleteAsync(unused.Id);
        await GetRequiredService<IDataSeeder>().SeedAsync();
        Assert.Equal(0, (await Customers.GetListAsync(new() { Search = "KH011" })).TotalCount);
    }

    [Fact]
    public async Task A_customer_takes_only_a_salesperson_of_its_distributor()
    {
        var lookups = await Customers.GetLookupsAsync();
        var input = await NewCustomerAsync();
        input.SalesPersonId = lookups.SalesPeople.First(x => x.ParentId != input.CompanyId).Id;
        await RefusedAsync(CatalogErrorCodes.CustomerSalesPerson, () => Customers.CreateAsync(input));
        input.SalesPersonId = lookups.SalesPeople.First(x => x.ParentId == input.CompanyId).Id;
        input.Address = "  12 Lê Lợi  ";
        var created = await Customers.CreateAsync(input);
        Assert.Equal(("KHMOI", "12 Lê Lợi"), (created.Code, created.Address));
        Assert.NotNull(created.SalesPerson);
        Assert.Equal(input.CompanyId, (await Orders.GetEditorLookupsAsync()).Customers.Single(x => x.Id == created.Id).ParentId);
    }

    private async Task<SaveCustomerDto> NewCustomerAsync()
    {
        var lookups = await Customers.GetLookupsAsync();
        return new()
        {
            Code = "khmoi", Name = "Khách mới", CompanyId = lookups.Companies.Single(x => x.Code == "NPP1").Id!.Value,
            CustomerClassId = lookups.CustomerClasses[0].Id!.Value, SalesChannelId = lookups.SalesChannels[0].Id!.Value,
            TerritoryId = lookups.Territories[0].Id!.Value
        };
    }

    // Khách hạng Vàng ở miền Nam mua 10 thùng trà chanh: được giảm giá, tặng hàng và trừ ngân sách.
    private async Task<SalesOrderPreviewInput> InputAsync()
    {
        var lookups = await Orders.GetEditorLookupsAsync();
        var product = lookups.Products.Single(x => x.Code == "SP001");
        return new()
        {
            Order = new()
            {
                CustomerId = lookups.Customers.Single(x => x.Code == "KH001").Id!.Value, OrderDate = new(2026, 12, 7),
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

    private async Task<decimal> UsageAsync() => await WithUnitOfWorkAsync(async () =>
        (await GetRequiredService<IRepository<PromotionBudget, Guid>>().GetListAsync()).Sum(x => x.UsedBudget) +
        (await GetRequiredService<IRepository<PromotionBudgetAllocation, Guid>>().GetListAsync()).Sum(x => x.UsedAmount) -
        (await GetRequiredService<IRepository<ProductWarehouse, Guid>>().GetListAsync()).Sum(x => x.QuantityOnHand));

    private static async Task<BusinessException> RefusedAsync(string code, Func<Task> call)
    {
        var exception = await Assert.ThrowsAsync<BusinessException>(call);
        Assert.Equal(code, exception.Code);
        return exception;
    }

    private static async Task<string> InUseAsync(Func<Task> call) =>
        (string)(await RefusedAsync(CatalogErrorCodes.InUse, call)).Data["Usage"]!;
}
