using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Numbering;
using AbpDemo.Promotions;
using AbpDemo.Settings;
using Volo.Abp.SettingManagement;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Data;

public class PromotionDataSeedContributor(IServiceProvider services, IUnitOfWorkManager unitOfWork, PromotionManager manager)
    : IDataSeedContributor, ITransientDependency
{
    private static readonly DateOnly CampaignStart = new(2026, 12, 1);
    private static readonly DateOnly CampaignEnd = new(2027, 1, 31);

    public async Task SeedAsync(DataSeedContext context)
    {
        if (context.TenantId.HasValue || services.GetService<IRepository<UnitOfMeasure, Guid>>() is null)
            return;

        await SeedOrderTypesAsync();
        // Lưu trước để bước gán bộ đánh số thấy các loại đơn vừa tạo.
        await unitOfWork.Current!.SaveChangesAsync();
        await SeedNumberingsAsync();
        await SeedProductsAsync();
        await SeedProductHierarchiesAsync();
        await SeedDistributionAsync();
        await SeedBudgetsAsync();

        var idx = 0;
        foreach (var definition in PromotionRules.Dimensions)
            await Insert(new PromotionDimension(Id<PromotionDimension>(definition.Code))
            {
                Code = definition.Code, DisplayOrder = ++idx, DimensionType = definition.Type,
                ProductBasedType = definition.ProductBased,
                SupportedOperators = JsonSerializer.Serialize(definition.Operators, PromotionRules.Json),
                AllowedPromotionTypes = JsonSerializer.Serialize(definition.AllowedTypes, PromotionRules.Json)
            });
        await unitOfWork.Current!.SaveChangesAsync();
        await SeedProgramsAsync();
    }

    // Chỉ tạo một lần: người dùng được đổi hoặc xoá dữ liệu mẫu ở màn Danh mục mà lần chạy sau không tạo lại.
    private async Task SeedOnceAsync(string marker, Func<Task<bool>> alreadySeeded, Func<Task> seed)
    {
        var settings = services.GetRequiredService<ISettingManager>();
        if (await settings.GetOrNullGlobalAsync(marker, false) == "1")
            return;
        if (!await alreadySeeded())
            await seed();
        await settings.SetGlobalAsync(marker, "1");
    }

    private Task SeedOrderTypesAsync() => SeedOnceAsync(AbpDemoSettingDefinitionProvider.SampleOrderTypeSeed,
        () => Repo<OrderType>().AnyAsync(x => true), async () =>
        {
            await Insert(new OrderType(Id<OrderType>("BH"))
                { Code = "BH", Name = "Đơn bán hàng", ApplyPromotion = true, IsDefault = true });
            await Insert(new OrderType(Id<OrderType>("MAU"))
                { Code = "MAU", Name = "Đơn hàng mẫu", ApplyPromotion = false });
        });

    private Task SeedNumberingsAsync() => SeedOnceAsync(AbpDemoSettingDefinitionProvider.SampleNumberingSeed,
        () => Task.FromResult(false), async () =>
        {
            var sequences = Repo<NumberingSequence>();
            var types = Repo<OrderType>();
            foreach (var (code, name, template, digits, typeCode) in new (string, string, string, int, string)[]
            {
                (NumberingFormat.DefaultCode, "Đơn bán hàng", "SO-{YY}{MM}-", 5, "BH"),
                ("MAU", "Đơn hàng mẫu", "MAU-{YY}{MM}-", 4, "MAU")
            })
            {
                var sequence = await sequences.FindAsync(x => x.Code == code)
                    ?? await sequences.InsertAsync(new(Id<NumberingSequence>(code))
                    {
                        Code = code, Name = name, Template = template, Digits = digits, Reset = NumberingReset.Month
                    }, autoSave: true);
                if (await types.FindAsync(x => x.Code == typeCode) is { NumberingSequenceId: null } type)
                {
                    type.NumberingSequenceId = sequence.Id;
                    await types.UpdateAsync(type);
                }
            }
        });

    private async Task SeedProductsAsync()
    {
        foreach (var (code, name) in new (string, string)[]
        {
            ("CHAI", "Chai"), ("LON", "Lon"), ("GOI", "Gói"), ("HOP", "Hộp"), ("LOC", "Lốc"), ("THUNG", "Thùng"), ("KG", "Kilôgam")
        })
            await Insert(new UnitOfMeasure(Id<UnitOfMeasure>(code)) { Code = code, Name = name });

        foreach (var (code, name, parent) in new (string, string, string?)[]
        {
            ("DU", "Đồ uống", null), ("TP", "Thực phẩm", null),
            ("NGK", "Nước giải khát", "DU"), ("NS", "Nước suối", "DU"), ("BIA", "Bia", "DU"), ("SUA", "Sữa", "DU"),
            ("MI", "Mì ăn liền", "TP"), ("BK", "Bánh kẹo", "TP"), ("GV", "Gia vị", "TP")
        })
            await Insert(new ProductClass(Id<ProductClass>(code))
                { Code = code, Name = name, ParentId = parent is null ? null : Id<ProductClass>(parent) });

        var products = new (string Name, string Class, string Unit, decimal Price)[]
        {
            ("Trà chanh 350 ml", "NGK", "CHAI", 10000), ("Nước cam 330 ml", "NGK", "LON", 12000),
            ("Soda chanh 330 ml", "NGK", "LON", 13000), ("Trà đào 450 ml", "NGK", "CHAI", 15000),
            ("Nước suối 500 ml", "NS", "CHAI", 6000), ("Nước suối 1,5 lít", "NS", "CHAI", 11000),
            ("Bia vàng 330 ml", "BIA", "LON", 18000), ("Bia đen 330 ml", "BIA", "LON", 22000),
            ("Sữa tươi có đường 180 ml", "SUA", "HOP", 9000), ("Sữa tươi không đường 180 ml", "SUA", "HOP", 9000),
            ("Sữa đậu nành 200 ml", "SUA", "HOP", 7500), ("Mì tôm chua cay", "MI", "GOI", 4500),
            ("Mì bò hầm", "MI", "GOI", 5500), ("Mì gà nấm", "MI", "GOI", 5500),
            ("Bánh quy bơ", "BK", "HOP", 42000), ("Kẹo gừng", "BK", "GOI", 19000),
            ("Bánh gạo giòn", "BK", "GOI", 17000), ("Muối tiêu chanh", "GV", "GOI", 10000),
            ("Nước mắm 500 ml", "GV", "CHAI", 58000), ("Đường mía 1 kg", "GV", "KG", 28000)
        };
        for (var idx = 0; idx < products.Length; idx++)
        {
            var (name, category, unit, price) = products[idx];
            var code = ProductCode(idx + 1);
            var productId = Id<Product>(code);
            await Insert(new Product(productId)
                { Code = code, Name = name, ProductClassId = Id<ProductClass>(category), BaseUomId = Id<UnitOfMeasure>(unit), SalesPrice = price });
            await InsertConversion(code, unit, 1);
            if (unit != "KG")
            {
                await InsertConversion(code, "LOC", 6);
                await InsertConversion(code, "THUNG", category == "MI" ? 30 : 24);
            }
        }

        foreach (var (code, name, members) in new (string, string, int[])[]
        {
            ("TET", "Giỏ hàng Tết", [1, 2, 15, 16, 19]),
            ("DUG", "Đồ uống giải khát", [1, 2, 3, 4, 5, 6]),
            ("BEP", "Bếp Việt", [12, 13, 14, 18, 19, 20])
        })
        {
            await Insert(new ProductGroup(Id<ProductGroup>(code)) { Code = code, Name = name });
            foreach (var idx in members)
            {
                var product = ProductCode(idx);
                await Insert(new ProductGroupItem(Id<ProductGroupItem>(code + product))
                    { ProductGroupId = Id<ProductGroup>(code), ProductId = Id<Product>(product) });
            }
        }
    }

    private Task SeedProductHierarchiesAsync() => SeedOnceAsync(AbpDemoSettingDefinitionProvider.SampleProductHierarchySeed,
        () => Repo<ProductHierarchy>().AnyAsync(x => true), async () =>
        {
            var rows = new (string Code, string Name, string? Parent, int Sort)[]
            {
                ("DU", "Đồ uống", null, 10),
                ("DU-NGK", "Nước giải khát", "DU", 10), ("DU-NGK-TRA", "Trà đóng chai", "DU-NGK", 10), ("DU-NGK-LON", "Nước ngọt lon", "DU-NGK", 20),
                ("DU-NS", "Nước suối", "DU", 20), ("DU-NS-NHO", "Chai nhỏ", "DU-NS", 10), ("DU-NS-LON", "Chai lớn", "DU-NS", 20),
                ("DU-BIA", "Bia", "DU", 30), ("DU-BIA-VANG", "Bia vàng", "DU-BIA", 10), ("DU-BIA-DEN", "Bia đen", "DU-BIA", 20),
                ("DU-SUA", "Sữa", "DU", 40), ("DU-SUA-TUOI", "Sữa tươi", "DU-SUA", 10),
                ("DU-SUA-TUOI-CD", "Có đường", "DU-SUA-TUOI", 10), ("DU-SUA-TUOI-KD", "Không đường", "DU-SUA-TUOI", 20),
                ("DU-SUA-HAT", "Sữa hạt", "DU-SUA", 20),
                ("TP", "Thực phẩm", null, 20), ("TP-MI", "Mì ăn liền", "TP", 10), ("TP-MI-GOI", "Mì gói", "TP-MI", 10),
                ("TP-BK", "Bánh kẹo", "TP", 20), ("TP-BK-BANH", "Bánh", "TP-BK", 10), ("TP-BK-KEO", "Kẹo", "TP-BK", 20),
                ("TP-GV", "Gia vị", "TP", 30), ("TP-GV-KHO", "Gia vị khô", "TP-GV", 10), ("TP-GV-NUOC", "Gia vị nước", "TP-GV", 20)
            };
            foreach (var (code, name, parent, sort) in rows)
                await Insert(new ProductHierarchy(Id<ProductHierarchy>(code))
                {
                    Code = code, Name = name, ParentId = parent is null ? null : Id<ProductHierarchy>(parent),
                    Level = parent is null ? 1 : rows.First(x => x.Code == parent).Parent is null ? 2 : Level(parent) + 1,
                    SortOrder = sort
                });

            var leafByProduct = new[]
            {
                "DU-NGK-TRA", "DU-NGK-LON", "DU-NGK-LON", "DU-NGK-TRA", "DU-NS-NHO", "DU-NS-LON", "DU-BIA-VANG", "DU-BIA-DEN",
                "DU-SUA-TUOI-CD", "DU-SUA-TUOI-KD", "DU-SUA-HAT", "TP-MI-GOI", "TP-MI-GOI", "TP-MI-GOI", "TP-BK-BANH", "TP-BK-KEO",
                "TP-BK-BANH", "TP-GV-KHO", "TP-GV-NUOC", "TP-GV-KHO"
            };
            var products = await Repo<Product>().GetListAsync(x => x.Code.StartsWith("SP"));
            var conversions = await Repo<ProductUom>().GetListAsync();
            var thung = Id<UnitOfMeasure>("THUNG");
            for (var index = 1; index <= 20; index++)
            {
                var code = ProductCode(index);
                var product = products.FirstOrDefault(x => x.Code == code);
                if (product is null) continue;
                if (product.ProductHierarchyId is null) product.ProductHierarchyId = Id<ProductHierarchy>(leafByProduct[index - 1]);
                if (product.SalesUomId is null) product.SalesUomId = product.BaseUomId;
                if (product.PurchaseUomId is null)
                    product.PurchaseUomId = conversions.Any(x => x.ProductId == product.Id && x.UomId == thung) ? thung : product.BaseUomId;
                await Repo<Product>().UpdateAsync(product);
            }

            static int Level(string code) => code.Count(x => x == '-') + 1;
        });

    private async Task SeedDistributionAsync()
    {
        foreach (var (code, name, parent) in new (string, string, string?)[]
        {
            ("BAC", "Miền Bắc", null), ("TRUNG", "Miền Trung", null), ("NAM", "Miền Nam", null),
            ("HN", "Hà Nội", "BAC"), ("HP", "Hải Phòng", "BAC"), ("QN", "Quảng Ninh", "BAC"),
            ("DN", "Đà Nẵng", "TRUNG"), ("HUE", "Huế", "TRUNG"), ("KH", "Khánh Hòa", "TRUNG"),
            ("HCM", "TP. Hồ Chí Minh", "NAM"), ("CT", "Cần Thơ", "NAM"), ("DONGNAI", "Đồng Nai", "NAM")
        })
            await Insert(new Territory(Id<Territory>(code))
                { Code = code, Name = name, ParentId = parent is null ? null : Id<Territory>(parent) });

        foreach (var (code, name, parent) in new (string, string, string?)[]
        {
            ("GT", "Kênh truyền thống", null), ("MT", "Kênh hiện đại", null), ("TH", "Tạp hóa", "GT"),
            ("DL", "Đại lý", "GT"), ("ST", "Siêu thị", "MT"), ("CHTL", "Cửa hàng tiện lợi", "MT")
        })
            await Insert(new SalesChannel(Id<SalesChannel>(code))
                { Code = code, Name = name, ParentId = parent is null ? null : Id<SalesChannel>(parent) });

        foreach (var (code, name) in new (string, string)[]
            { ("SFA", "SFA"), ("DMS", "DMS"), ("TELESALES", "Bán hàng qua điện thoại"), ("WEB", "Đặt hàng trực tuyến") })
            await Insert(new PromotionChannel(Id<PromotionChannel>(code)) { Code = code, Name = name });
        foreach (var (code, name) in new (string, string)[] { ("GOLD", "Vàng"), ("SILVER", "Bạc"), ("BRONZE", "Đồng") })
            await Insert(new CustomerClass(Id<CustomerClass>(code)) { Code = code, Name = name });
        foreach (var (code, name) in new (string, string)[] { ("VIP", "Khách hàng thân thiết"), ("TET", "Khách hàng Tết") })
            await Insert(new CustomerGroup(Id<CustomerGroup>(code)) { Code = code, Name = name });

        // Bản cài cũ đã có sẵn dữ liệu này; từ nay người dùng tự quản lý ở màn Danh mục.
        await SeedOnceAsync(AbpDemoSettingDefinitionProvider.SampleDistributorSeed, () =>
        {
            var sampleIds = new[] { "NPP1", "NPP2", "NPP3" }.Select(Id<Company>).ToArray();
            return Repo<Company>().AnyAsync(x => sampleIds.Contains(x.Id));
        }, SeedDistributorsAsync);
    }

    private async Task SeedDistributorsAsync()
    {
        var regions = new[]
        {
            ("NAM", "Nhà phân phối Sài Gòn", new[] { "HCM", "CT", "DONGNAI" }),
            ("BAC", "Nhà phân phối Hà Nội", new[] { "HN", "HP", "QN" }),
            ("TRUNG", "Nhà phân phối Đà Nẵng", new[] { "DN", "HUE", "KH" })
        };
        string[] customers =
        [
            "Tạp hóa An Phú", "Đại lý Bình Minh", "Siêu thị Cầu Giấy", "Cửa hàng Dừa Xanh", "Tạp hóa Hải Yến",
            "Siêu thị Hồng Hà", "Đại lý Kim Ngân", "Tạp hóa Lam Sơn", "Cửa hàng Mai Vàng", "Siêu thị Ngọc Lan",
            "Đại lý Phúc Lộc", "Tạp hóa Quê Việt", "Cửa hàng Sen Trắng", "Siêu thị Thuận An", "Tạp hóa Vạn Hưng"
        ];

        for (var idx = 0; idx < regions.Length; idx++)
        {
            var (region, companyName, provinces) = regions[idx];
            var code = "NPP" + (idx + 1);
            var companyId = Id<Company>(code);
            await Insert(new Company(companyId) { Code = code, Name = companyName, TerritoryId = Id<Territory>(provinces[0]) });
            for (var staff = 0; staff < 2; staff++)
            {
                var staffCode = "NV" + (idx * 2 + staff + 1).ToString("D2");
                await Insert(new SalesPerson(Id<SalesPerson>(staffCode))
                    { Code = staffCode, Name = new[] { "Nguyễn Minh Anh", "Trần Hoàng Bảo", "Lê Thu Hà",
                        "Phạm Đức Long", "Võ Thanh Mai", "Đỗ Quốc Nam" }[idx * 2 + staff], CompanyId = companyId });
            }
            for (var i = 0; i < 5; i++)
            {
                var customerCode = "KH" + (idx * 5 + i + 1).ToString("D3");
                var customerId = Id<Customer>(customerCode);
                await Insert(new Customer(customerId)
                {
                    Code = customerCode, Name = customers[idx * 5 + i],
                    CustomerClassId = Id<CustomerClass>(new[] { "GOLD", "SILVER", "BRONZE" }[i % 3]),
                    SalesChannelId = Id<SalesChannel>(new[] { "TH", "DL", "ST", "CHTL" }[i % 4]),
                    TerritoryId = Id<Territory>(provinces[i % 3]), CompanyId = companyId,
                    SalesPersonId = Id<SalesPerson>("NV" + (idx * 2 + i % 2 + 1).ToString("D2"))
                });
                foreach (var group in new[] { "VIP", "TET" }.Where(g => g == "VIP" ? i % 3 == 0 : i < 2))
                    await Insert(new CustomerGroupItem(Id<CustomerGroupItem>(group + customerCode))
                        { CustomerId = customerId, CustomerGroupId = Id<CustomerGroup>(group) });
            }

            var warehouse = "KHO-" + region;
            var warehouseId = Id<Warehouse>(warehouse);
            await Insert(new Warehouse(warehouseId) { Code = warehouse, Name = "Kho " + companyName, CompanyId = companyId });
            foreach (var section in new[] { "A", "B" })
            {
                var area = warehouse + "-" + section;
                await Insert(new WarehouseLocation(Id<WarehouseLocation>(area))
                    { Code = area, Name = "Khu " + section + " · " + warehouse, WarehouseId = warehouseId });
            }
            for (var i = 1; i <= 20; i++)
            {
                var product = ProductCode(i);
                await Insert(new ProductWarehouse(Id<ProductWarehouse>(product + warehouse))
                    { ProductId = Id<Product>(product), WarehouseId = warehouseId, QuantityOnHand = i % 9 == 0 ? 4 : 500 });
            }
        }
    }

    private async Task SeedBudgetsAsync()
    {
        var settings = services.GetRequiredService<ISettingManager>();
        const string marker = AbpDemoSettingDefinitionProvider.SampleBudgetSeed;
        if (await settings.GetOrNullGlobalAsync(marker, false) == "1")
            return;

        var samples = new (string Code, string Name, BudgetUnit Unit, decimal Total, BudgetAllocationTarget Target)[]
        {
            ("NS-TIEN", "Ngân sách giảm tiền Tết", BudgetUnit.Amount, 90_000_000, BudgetAllocationTarget.Company),
            ("NS-QUA", "Ngân sách hàng tặng", BudgetUnit.Quantity, 3_000, BudgetAllocationTarget.Company),
            ("NS-SUAT", "Ngân sách suất ưu đãi", BudgetUnit.Portion, 900, BudgetAllocationTarget.Company),
            ("NS-NV", "Ngân sách theo nhân viên", BudgetUnit.Amount, 60_000_000, BudgetAllocationTarget.Salesperson)
        };

        // Existing installations already seeded these fixtures. Their allocations may now be edited or removed.
        var sampleIds = samples.Select(x => Id<PromotionBudget>(x.Code)).ToArray();
        if (await Repo<PromotionBudget>().AnyAsync(x => sampleIds.Contains(x.Id)))
        {
            await settings.SetGlobalAsync(marker, "1");
            return;
        }

        foreach (var (code, name, unit, total, target) in samples)
        {
            var budgetId = Id<PromotionBudget>(code);
            await Insert(new PromotionBudget(budgetId)
            {
                Code = code, Description = name, ApplyFor = unit, AllocateTo = target,
                FromDate = new(2026, 1, 1), ToDate = new(2027, 12, 31), Status = BudgetStatus.Completed,
                TotalBudget = total, RemainingBudget = total, AllocatedBudget = total
            });
            var company = target == BudgetAllocationTarget.Company;
            var count = company ? 3 : 6;
            for (var idx = 1; idx <= count; idx++)
                await Insert(new PromotionBudgetAllocation(Id<PromotionBudgetAllocation>(code + idx))
                {
                    PromotionBudgetId = budgetId, AllocatedAmount = total / count,
                    CompanyId = company ? Id<Company>("NPP" + idx) : null,
                    SalesPersonId = company ? null : Id<SalesPerson>("NV" + idx.ToString("D2"))
                });
        }
        await settings.SetGlobalAsync(marker, "1");
    }

    private async Task SeedProgramsAsync()
    {
        var southSoftDrinks = Rule(Predicate("PRODUCT_CLASS", "NGK", "BASE"), Predicate("TERRITORY", "NAM"));
        var gold = Rule(Predicate("CUSTOMER_PRICE_CLASS", "GOLD"));
        await Program("TET27-NGK", "Tết 2027 · Giảm giá nước giải khát miền Nam", PromotionType.L, PromoBy.P, BreakBy.A,
            southSoftDrinks, [new("Giảm 5% từ 100.000 ₫", 100_000, 5), new("Giảm 10% từ 300.000 ₫", 300_000, 10)]);
        await Program("TET27-THUNG", "Tết 2027 · Mua thùng trà chanh nhận quà", PromotionType.L, PromoBy.Q, BreakBy.Q,
            Rule(Predicate("PRODUCT", "SP001", "THUNG")),
            [new("Mua 5 thùng tặng 6 chai", 5, GiftProduct: "SP001", GiftUnit: "CHAI", GiftQty: 6),
             new("Mua 10 thùng tặng 1 thùng", 10, GiftProduct: "SP001", GiftUnit: "THUNG", GiftQty: 1)]);
        await Program("TET27-VANG", "Tết 2027 · Ưu đãi đơn hàng khách hạng Vàng", PromotionType.D, PromoBy.A, BreakBy.A,
            gold, [new("Giảm 30.000 ₫ từ 350.000 ₫", 350_000, 30_000, "NS-TIEN")]);
        await Program("TET27-COMBO", "Tết 2027 · Combo giỏ hàng Tết", PromotionType.G, PromoBy.AQ, BreakBy.A,
            Rule(Predicate("PRODUCT_GROUP", "TET", "BASE"),
                new RuleNode("MUST_HAVE", Values: [new(Code: "SP001", Quantity: 1, UomCode: "BASE"), new(Code: "SP015", Quantity: 1, UomCode: "BASE")])),
            [new("Giảm 15.000 ₫ và tặng kẹo gừng", 150_000, 15_000, GiftProduct: "SP016", GiftUnit: "GOI", GiftQty: 1)], complete: false);
        await Program("KM-HET-HAN", "Ưu đãi tháng 11 đã hết hạn", PromotionType.D, PromoBy.A, BreakBy.A,
            PromotionRules.DefaultJson, [new("Giảm 10.000 ₫ từ 150.000 ₫", 150_000, 10_000)], expired: true);

        await Insert(new PromotionPredicatePreset(Id<PromotionPredicatePreset>("NGK-NAM"))
        {
            Name = "Nước giải khát miền Nam", Description = "Ngành hàng nước giải khát và vùng miền Nam.",
            PromotionType = PromotionType.L, RuleTreeJson = southSoftDrinks, IsShared = true
        });
        await Insert(new PromotionPredicatePreset(Id<PromotionPredicatePreset>("HANG-VANG"))
        {
            Name = "Khách hàng hạng Vàng", Description = "Khớp hạng giá Vàng của khách hàng.",
            PromotionType = PromotionType.D, RuleTreeJson = gold, IsShared = true
        });
    }

    private async Task Program(string code, string description, PromotionType type, PromoBy promoBy, BreakBy breakBy,
        string rules, IReadOnlyList<Tier> values, bool complete = true, bool expired = false)
    {
        var id = Id<PromotionProgram>(code);
        if (await ProgramExistsAsync(id))
            return;
        var program = new PromotionProgram(id)
        {
            Code = code, Description = description, PromotionType = type, ApplyFor = type == PromotionType.D ? "C" : "P",
            PromoBy = promoBy, BreakBy = breakBy, FromDate = expired ? new DateOnly(2026, 11, 1) : CampaignStart,
            ToDate = expired ? new DateOnly(2026, 11, 30) : CampaignEnd, PromoEndDate = true, AutoAddFreeItem = true
        };
        var breaks = new List<PromotionBreak>();
        var gifts = new List<PromotionFreeItem>();
        foreach (var row in values)
        {
            var idx = breaks.Count + 1;
            var tier = new PromotionBreak(Id<PromotionBreak>(code + idx))
            {
                PromotionProgramId = id, Idx = idx, Description = row.Description, BreakValue = row.Value,
                Discount = row.Discount, PromotionBudgetId = row.Budget is null ? null : Id<PromotionBudget>(row.Budget)
            };
            breaks.Add(tier);
            if (row.GiftProduct is not null)
                gifts.Add(new(Id<PromotionFreeItem>(code + idx))
                {
                    PromotionBreakId = tier.Id, PromotionProgramId = id, Idx = 1, ProductId = Id<Product>(row.GiftProduct),
                    UomId = Id<UnitOfMeasure>(row.GiftUnit!), Quantity = row.GiftQty
                });
        }
        await manager.SaveAsync(program, rules, breaks, gifts, new HashSet<Guid>(), true);
        await Insert(new PromotionHistory(Id<PromotionHistory>(code + "-CREATED"))
            { PromotionProgramId = id, Action = PromotionAction.Created });
        if (complete)
        {
            program.Complete();
            await Insert(new PromotionHistory(Id<PromotionHistory>(code + "-COMPLETED"))
                { PromotionProgramId = id, Action = PromotionAction.Completed });
        }
    }

    private async Task<bool> ProgramExistsAsync(Guid id)
    {
        using (services.GetRequiredService<IDataFilter>().Disable<Volo.Abp.ISoftDelete>())
            return await Repo<PromotionProgram>().AnyAsync(x => x.Id == id);
    }

    private Task InsertConversion(string product, string unit, decimal rate) =>
        Insert(new ProductUom(Id<ProductUom>(product + unit))
            { ProductId = Id<Product>(product), UomId = Id<UnitOfMeasure>(unit), ConversionRate = rate });

    private IRepository<T, Guid> Repo<T>() where T : class, IEntity<Guid> =>
        services.GetRequiredService<IRepository<T, Guid>>();

    private async Task Insert<T>(T item) where T : class, IEntity<Guid>
    {
        if (!await Repo<T>().AnyAsync(x => x.Id == item.Id))
            await Repo<T>().InsertAsync(item);
    }

    private static Guid Id<T>(string code) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"AbpDemo.PromotionSeed/{typeof(T).Name}/{code}")).AsSpan(0, 16));

    private static string ProductCode(int idx) => $"SP{idx:D3}";
    private static RuleNode Predicate(string dimension, string code, string? uom = null) =>
        new("PREDICATE", Dimension: dimension, Operator: "IN", UomCode: uom, Values: [new(Code: code)]);
    private static string Rule(params RuleNode[] nodes) =>
        JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, new("ANY", [new("ALL", nodes)])), PromotionRules.Json);

    private sealed record Tier(string Description, decimal Value, decimal Discount = 0, string? Budget = null,
        string? GiftProduct = null, string? GiftUnit = null, decimal GiftQty = 0);
}
