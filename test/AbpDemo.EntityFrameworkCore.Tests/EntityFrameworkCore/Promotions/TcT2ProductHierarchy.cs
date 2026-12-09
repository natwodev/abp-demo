using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT2App
{
    [Fact]
    public async Task T2_Product_hierarchy_parent_matches_leaf_and_not_in_rejects_it()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var root = await Repository<ProductHierarchy>().InsertAsync(new(System.Guid.NewGuid()) { Code = "T2-DU", Name = "Đồ uống", Level = 1 });
            var leaf = await Repository<ProductHierarchy>().InsertAsync(new(System.Guid.NewGuid()) { Code = "T2-TRA", Name = "Trà", ParentId = root.Id, Level = 2 });
            var product = await Repository<Product>().GetAsync(x => x.Code == "SP001");
            product.ProductHierarchyId = leaf.Id;
            await Repository<Product>().UpdateAsync(product);
        });
        var applies = await OfferAsync("T2-HIERARCHY-IN", ruleJson: Rule("PRODUCT_HIERARCHY", "T2-DU", "BASE"),
            type: PromotionType.L, promoBy: PromoBy.P, threshold: 1m, discount: 10m);
        var excluded = await OfferAsync("T2-HIERARCHY-NOT", ruleJson: RuleNotIn("PRODUCT_HIERARCHY", "T2-DU", "BASE"),
            type: PromotionType.L, promoBy: PromoBy.P, threshold: 1m, discount: 10m);

        var result = await SimulateAsync(await InputAsync(quantity: 1m, price: 10_000m));

        Assert.Contains(result.Applied, x => x.ProgramId == applies.PromotionProgramId);
        AssertRejected(result, excluded, PromotionReason.RuleNotMatched);
    }

    private static string RuleNotIn(string dimension, string code, string? uom = null) =>
        System.Text.Json.JsonSerializer.Serialize(new RuleTree(PromotionRules.Version,
            new RuleNode("PREDICATE", Dimension: dimension, Operator: "NOT_IN", UomCode: uom,
                Values: [new(Code: code)])), PromotionRules.Json);
}
