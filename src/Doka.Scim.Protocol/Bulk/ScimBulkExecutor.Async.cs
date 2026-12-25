namespace Doka.Scim.Protocol.Bulk;

public static partial class ScimBulkExecutor
{
    /// <summary>
    ///     Resolves all knowable subjects before asynchronous acceptance, preserving original correlation and ordering
    ///     dependencies.
    /// </summary>
    public static IReadOnlyList<ScimAsyncBulkPart>? PlanAsyncAcceptance(
        ScimBulkRequest request,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        Uri serviceBase
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(serviceBase);

        return PlanAsyncAcceptance(request, types, serviceBase, new ScimFilterLimits());
    }

    internal static IReadOnlyList<ScimAsyncBulkPart>? PlanAsyncAcceptance(
        ScimBulkRequest request,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        Uri serviceBase,
        ScimFilterLimits limits
    )
    {
        ScimServiceBase.Validate(serviceBase);
        var work = request
            .Entries
            .Select((entry, index) => Prepare(entry, index, types, limits, request))
            .ToArray();

        if (work.Any(entry => entry.Type is null
            || entry.Entry.Method is not (ScimHttpMethods.Post
                or ScimHttpMethods.Put
                or ScimHttpMethods.Patch
                or ScimHttpMethods.Delete)
            || entry.Entry is { Method: ScimHttpMethods.Post, BulkId: null }
            || (entry.Entry.Method != ScimHttpMethods.Post && entry.Id is null)))
        {
            return null;
        }

        var producers = work
            .Where(item => item.Entry.Method == ScimHttpMethods.Post)
            .ToDictionary(item => item.ProducerId, item => item.Index, StringComparer.Ordinal);

        // WHY: An unknown item subject requires synchronous handling before any host identity allocation.
        if (work.Any(item
            => item.Id is { } id && ScimBulkReferences.IsSurrogate(id) && !producers.ContainsKey(id[7..])))
        {
            return null;
        }

        ResolveComponents(work);
        var reservations = ReserveProducers(request, serviceBase, work, producers.Count);
        var result = new ScimAsyncBulkPart?[work.Length];
        var rank = 0;
        var pending = new Stack<Work>();
        HashSet<int> visiting = [];
        foreach (var first in work)
        {
            pending.Push(first);
            visiting.Add(first.Index);
            while (pending.TryPeek(out var item))
            {
                if (result[item.Index] is not null)
                {
                    pending.Pop();
                    visiting.Remove(item.Index);
                    continue;
                }

                if (item.Error is null
                    && item.NextDependency < item.Dependencies.Length)
                {
                    VisitDependency(work, item, producers, result, pending, visiting);
                    continue;
                }

                if (item.Component is { } component)
                {
                    PlanComponent(
                        request,
                        item,
                        component,
                        producers,
                        reservations,
                        result,
                        ref rank);
                }
                else
                {
                    result[item.Index] = PlanPart(request, item, producers, reservations, rank++);
                }
            }
        }

        return Array.AsReadOnly(
            result
                .Select(part => part ?? throw new InvalidOperationException("A Bulk operation was left unplanned."))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    private static Dictionary<string, ScimBulkTarget> ReserveProducers(
        ScimBulkRequest request,
        Uri serviceBase,
        Work[] work,
        int producerCount
    )
    {
        var reservations = new Dictionary<string, ScimBulkTarget>(producerCount, StringComparer.Ordinal);
        foreach (var item in work.Where(entry => entry.Entry.Method == ScimHttpMethods.Post))
        {
            reservations.Add(item.ProducerId, Reservation(request, serviceBase.AbsoluteUri, item));
        }

        return reservations;
    }

    /// <summary>
    ///     Advances to the next dependency of the item and schedules its producer when it is still unplanned.
    /// </summary>
    private static void VisitDependency(
        Work[] work,
        Work item,
        Dictionary<string, int> producers,
        ScimAsyncBulkPart?[] result,
        Stack<Work> pending,
        HashSet<int> visiting
    )
    {
        if (!producers.TryGetValue(item.Dependencies[item.NextDependency++], out var dependency))
        {
            item.Error = new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "A Bulk reference could not be resolved.");

            return;
        }

        if (result[dependency] is not null)
        {
            return;
        }

        if (!visiting.Add(dependency))
        {
            throw new InvalidOperationException("The Bulk dependency component was not condensed.");
        }

        pending.Push(work[dependency]);
    }

    private static void PlanComponent(
        ScimBulkRequest request,
        Work item,
        Work[] component,
        Dictionary<string, int> producers,
        Dictionary<string, ScimBulkTarget> reservations,
        ScimAsyncBulkPart?[] result,
        ref int rank
    )
    {
        IReadOnlyList<int> indices = component
            .Select(member => member.Index)
            .ToImmutableArray();

        IReadOnlyList<int> external = item
            .Dependencies
            .Where(producers.ContainsKey)
            .Select(idValue => producers[idValue])
            .ToImmutableArray();

        foreach (var member in component)
        {
            var commandData = item.Error is null
                ? member.PreparedReferences.Resolve(reservations)
                : null;

            result[member.Index] = new ScimAsyncBulkPart(
                member.Index,
                rank++,
                member.Entry.BulkId,
                reservations[member.ProducerId].ResourceId,
                member.Command(null, commandData),
                external,
                request.FailOnErrors,
                item.Error) { Cycle = indices };
        }
    }

    private static ScimAsyncBulkPart PlanPart(
        ScimBulkRequest request,
        Work item,
        Dictionary<string, int> producers,
        Dictionary<string, ScimBulkTarget> reservations,
        int rank
    )
    {
        var id = item.Id;
        if (id is not null
            && ScimBulkReferences.IsSurrogate(id))
        {
            id = reservations[id[7..]].ResourceId;
        }

        var subject = id ?? reservations[item.ProducerId].ResourceId;
        var data = item.Error is null
            ? item.PreparedReferences.Resolve(reservations)
            : null;

        var dependencies = item
            .Dependencies
            .Where(producers.ContainsKey)
            .Select(idValue => producers[idValue])
            .ToImmutableArray();

        var command = item.Command(id, data, item.Entry.Version);

        return new ScimAsyncBulkPart(
            item.Index,
            rank,
            item.Entry.BulkId,
            subject,
            command,
            dependencies,
            request.FailOnErrors,
            item.Error);
    }
}
