using System;
using System.Collections.Generic;
using System.Linq;
using Volo.Abp;

namespace AbpDemo.Catalog;

/// <summary>Quy đổi qua đơn vị lưu kho: SL × hệ số nguồn ÷ hệ số đích.</summary>
public static class ProductUomConversion
{
    public static decimal Convert(decimal quantity, Guid fromUomId, Guid toUomId, IReadOnlyCollection<ProductUom> rows)
    {
        if (fromUomId == toUomId)
            return quantity;
        var from = rows.FirstOrDefault(x => x.UomId == fromUomId)?.ConversionRate;
        var to = rows.FirstOrDefault(x => x.UomId == toUomId)?.ConversionRate;
        if (from is not > 0 || to is not > 0)
            throw new BusinessException(CatalogErrorCodes.ConversionMissing);
        return quantity * from.Value / to.Value;
    }
}
