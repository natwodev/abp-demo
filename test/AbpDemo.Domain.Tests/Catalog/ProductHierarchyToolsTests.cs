using System;
using AbpDemo.Catalog;
using Xunit;

namespace AbpDemo;

public class ProductHierarchyToolsTests
{
    [Fact]
    public void Finds_every_descendant_once()
    {
        var root = new ProductHierarchy(Guid.NewGuid());
        var child = new ProductHierarchy(Guid.NewGuid()) { ParentId = root.Id };
        var leaf = new ProductHierarchy(Guid.NewGuid()) { ParentId = child.Id };
        var sibling = new ProductHierarchy(Guid.NewGuid()) { ParentId = root.Id };

        var found = ProductHierarchyTools.Descendants([root, child, leaf, sibling], root.Id);

        Assert.Equal(4, found.Count);
        Assert.Contains(leaf.Id, found);
    }
}
