using System;
using System.Collections.Generic;
using System.Linq;

namespace AbpDemo.Catalog;

public static class ProductHierarchyTools
{
    public static HashSet<Guid> Descendants(IEnumerable<ProductHierarchy> rows, Guid root)
    {
        var children = rows.ToLookup(x => x.ParentId);
        var found = new HashSet<Guid> { root };
        var pending = new Queue<Guid>();
        pending.Enqueue(root);
        while (pending.TryDequeue(out var parent))
            foreach (var child in children[parent])
                if (found.Add(child.Id))
                    pending.Enqueue(child.Id);
        return found;
    }
}
