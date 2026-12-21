namespace Doka.Scim.Protocol.Bulk;

public static partial class ScimBulkExecutor
{
    private static void ResolveComponents(
        Work[] work
    )
    {
        // WHY: Only POST operations produce a bulkId, so a cycle needs an outgoing dependency from a producer.
        if (work.All(item => item.Entry.Method != ScimHttpMethods.Post || item.Dependencies.Length == 0))
        {
            return;
        }

        var edges = ProducerEdges(work);
        var reverse = ReverseEdges(edges);
        var order = FinishOrder(edges);
        var seen = new bool[work.Length];
        while (order.TryPop(out var start))
        {
            if (seen[start])
            {
                continue;
            }

            var component = CollectComponent(start, reverse, seen);
            if (component.Count == 1
                && !edges[start]
                    .Contains(start))
            {
                continue;
            }

            component.Sort();
            AssignComponent(work, component);
        }
    }

    /// <summary>Lists, for each operation, the positions of the producers it references.</summary>
    private static int[][] ProducerEdges(
        Work[] work
    )
    {
        var producers = work
            .Where(item => item.Entry is { Method: ScimHttpMethods.Post, BulkId: not null })
            .ToDictionary(item => item.ProducerId, StringComparer.Ordinal);

        return work
            .Select(item => item
                .Dependencies
                .Where(producers.ContainsKey)
                .Select(id => producers[id].Index)
                .ToArray())

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static List<int>[] ReverseEdges(
        int[][] edges
    )
    {
        var reverse = edges
            .Select(_ => new List<int>())
            .ToArray();

        for (var i = 0; i < edges.Length; i++)
        {
            foreach (var target in edges[i])
            {
                reverse[target]
                    .Add(i);
            }
        }

        return reverse;
    }

    /// <summary>Returns the operations in order of completed depth-first visits, the last finished on top.</summary>
    private static Stack<int> FinishOrder(
        int[][] edges
    )
    {
        var order = new Stack<int>();
        var seen = new bool[edges.Length];
        for (var start = 0; start < edges.Length; start++)
        {
            if (seen[start])
            {
                continue;
            }

            var stack = new Stack<(int Index, int Next)>();
            stack.Push((start, 0));
            seen[start] = true;
            while (stack.TryPop(out var frame))
            {
                if (frame.Next == edges[frame.Index].Length)
                {
                    order.Push(frame.Index);
                    continue;
                }

                var target = edges[frame.Index][frame.Next];
                stack.Push((frame.Index, frame.Next + 1));
                if (!seen[target])
                {
                    seen[target] = true;
                    stack.Push((target, 0));
                }
            }
        }

        return order;
    }

    private static List<int> CollectComponent(
        int start,
        List<int>[] reverse,
        bool[] seen
    )
    {
        List<int> component = [];
        var stack = new Stack<int>();
        stack.Push(start);
        seen[start] = true;
        while (stack.TryPop(out var index))
        {
            component.Add(index);
            var previous = reverse[index];

            // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < previous.Count; position++)
            {
                if (!seen[previous[position]])
                {
                    seen[previous[position]] = true;
                    stack.Push(previous[position]);
                }
            }
        }

        return component;
    }

    private static void AssignComponent(
        Work[] work,
        List<int> component
    )
    {
        var items = component
            .Select(index => work[index])
            .ToArray();

        var internalIds = items
            .Select(item => item.ProducerId)
            .ToHashSet(StringComparer.Ordinal);

        var external = items
            .SelectMany(item => item.Dependencies)
            .Where(id => !internalIds.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (var item in items)
        {
            item.Component = items;
            item.Dependencies = external;
        }
    }

    private static ScimBulkTarget Reservation(
        ScimBulkRequest request,
        string root,
        Work item
    )
    {
        var type = item.ResolvedType;
        var id = request.Allocate(type.Name);

        return new ScimBulkTarget(id, ScimServiceBase.ResourceLocation(root, type, id));
    }
}
