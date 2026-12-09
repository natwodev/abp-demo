using System;
using AbpDemo.Catalog;
using Xunit;

namespace AbpDemo;

public class ProductUomConversionTests
{
    [Fact]
    public void Converts_via_the_stock_unit()
    {
        var baseUom = Guid.NewGuid();
        var caseUom = Guid.NewGuid();
        var packUom = Guid.NewGuid();
        var rows = new[]
        {
            new ProductUom(Guid.NewGuid()) { UomId = baseUom, ConversionRate = 1 },
            new ProductUom(Guid.NewGuid()) { UomId = caseUom, ConversionRate = 24 },
            new ProductUom(Guid.NewGuid()) { UomId = packUom, ConversionRate = 6 }
        };

        Assert.Equal(8m, ProductUomConversion.Convert(2m, caseUom, packUom, rows));
        Assert.Equal(2m, ProductUomConversion.Convert(2m, caseUom, caseUom, rows));
    }
}
