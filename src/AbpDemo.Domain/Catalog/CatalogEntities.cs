using System;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Entities.Auditing;

namespace AbpDemo.Catalog;

public class OrderType(Guid id) : Entity<Guid>(id)
{
    public const int MaxCodeLength = 32;
    public const int MaxNameLength = 128;

    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool ApplyPromotion { get; set; } = true;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Bộ đánh số của đơn thuộc loại này; trống thì dùng bộ mặc định «DH».</summary>
    public Guid? NumberingSequenceId { get; set; }
}

public class UnitOfMeasure(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Cây ngành hàng độc lập với Nhóm sản phẩm (ProductClass).</summary>
public class ProductHierarchy(Guid id) : AuditedEntity<Guid>(id)
{
    public const int MaxCodeLength = 50;
    public const int MaxNameLength = 300;

    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Name2 { get; set; }
    public Guid? ParentId { get; set; }
    public int Level { get; set; }
    public int SortOrder { get; set; }
}

public class ProductClass(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
}

public class Product(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid ProductClassId { get; set; }
    /// <summary>Nút cây sản phẩm; trống giữ tương thích dữ liệu cũ.</summary>
    public Guid? ProductHierarchyId { get; set; }
    public Guid BaseUomId { get; set; }
    /// <summary>Đơn vị bán/mua mặc định; trống nghĩa là dùng đơn vị lưu kho.</summary>
    public Guid? SalesUomId { get; set; }
    public Guid? PurchaseUomId { get; set; }
    public decimal SalesPrice { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ProductUom(Guid id) : Entity<Guid>(id)
{
    public Guid ProductId { get; set; }
    public Guid UomId { get; set; }
    public decimal ConversionRate { get; set; }
}

public class ProductGroup(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public class ProductGroupItem(Guid id) : Entity<Guid>(id)
{
    public Guid ProductGroupId { get; set; }
    public Guid ProductId { get; set; }
}

public class Territory(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
}

public class SalesChannel(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
}

public class PromotionChannel(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public class Company(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? TerritoryId { get; set; }
}

public class SalesPerson(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid CompanyId { get; set; }
}

public class CustomerClass(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public class Customer(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid CustomerClassId { get; set; }
    public Guid SalesChannelId { get; set; }
    public Guid TerritoryId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? SalesPersonId { get; set; }
    public string? Address { get; set; }
}

public class CustomerGroup(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public class CustomerGroupItem(Guid id) : Entity<Guid>(id)
{
    public Guid CustomerGroupId { get; set; }
    public Guid CustomerId { get; set; }
}

public class Warehouse(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid CompanyId { get; set; }
}

public class WarehouseLocation(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid WarehouseId { get; set; }
}

public class ProductWarehouse(Guid id) : Entity<Guid>(id)
{
    public Guid ProductId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal QuantityOnHand { get; set; }
}
