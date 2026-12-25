namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    internal static bool IsWithinPrivateParent(
        ScimResourceTypeDefinition type,
        string pointer
    )
    {
        if (!pointer.StartsWith('/'))
        {
            return false;
        }

        var segments = pointer.Split('/');
        var schema = type.BaseSchema;
        var index = 1;
        var extensionSegment = segments[index];
        var extension =
            type.Extensions.FirstOrDefault(item => ScimJsonPointer.Escape(item.Schema.Id) == extensionSegment);

        if (extension is not null)
        {
            schema = extension.Schema;
            index++;
        }

        return IsCustomSchema(schema)
            && index < segments.Length - 1
            && schema.TryGetAttribute(segments[index], out var field)
            && field is { Type: ScimAttributeType.Complex, IsPrivateInput: true };
    }

    internal static async Task ApplyPrivateServerValuesAsync(
        ScimResourceTypeDefinition type,
        Dictionary<string, JsonElement> values,
        Dictionary<string, JsonElement> priorOwners,
        IReadOnlyDictionary<string, int?[]> retainedOwners,
        bool generatorRequested,
        ScimFilterEvaluator evaluator,
        Func<CancellationToken, Task<IReadOnlyDictionary<string, JsonElement>>>? generate,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, JsonElement>>>?
            generatePrivateChildren,
        HashSet<string> changed,
        CancellationToken cancellationToken
    )
    {
        var slots = new Dictionary<string, (ScimAttributeDefinition Child, bool Eligible)>(StringComparer.Ordinal);
        List<(string Pointer, ScimPrivateFieldPath Field)> owners = [];
        generatorRequested |= CollectPrivateSlots(
            type,
            values,
            priorOwners,
            retainedOwners,
            evaluator,
            slots,
            owners);

        if (!generatorRequested)
        {
            return;
        }

        var pending = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (generate is not null)
        {
            var assignments = await generate(cancellationToken)
                .ConfigureAwait(false);

            AcceptGeneratedValues(type, slots, pending, assignments);
        }

        if (generatePrivateChildren is not null)
        {
            var targets = slots
                .Where(item => item.Value.Eligible)
                .Select(item => item.Key)
                .Order(StringComparer.Ordinal)
                .ToArray();

            if (targets.Length != 0)
            {
                var assignments = await generatePrivateChildren(targets, cancellationToken)
                    .ConfigureAwait(false);

                AcceptGeneratedChildren(slots, pending, assignments);
            }
        }

        if (slots.Any(item => item.Value.Eligible && item.Value.Child.Required && !pending.ContainsKey(item.Key)))
        {
            throw InvalidServerValues();
        }

        if (pending.Count != 0)
        {
            AssignPrivateServerValues(type, values, evaluator, owners, pending, changed);
        }
    }

    /// <summary>
    ///     Records each read-only child slot of the custom private owners and whether it may be generated.
    /// </summary>
    /// <returns>True when any slot may receive a generated value.</returns>
    private static bool CollectPrivateSlots(
        ScimResourceTypeDefinition type,
        Dictionary<string, JsonElement> values,
        Dictionary<string, JsonElement> priorOwners,
        IReadOnlyDictionary<string, int?[]> retainedOwners,
        ScimFilterEvaluator evaluator,
        Dictionary<string, (ScimAttributeDefinition Child, bool Eligible)> slots,
        List<(string Pointer, ScimPrivateFieldPath Field)> owners
    )
    {
        var eligibleSlot = false;
        foreach (var (pointer, value) in values)
        {
            var field = ScimPrivateFieldPath.BindStored(type, pointer);
            if (!IsCustomSchema(field.Schema)
                || !field.Field.IsPrivateInput
                || field.Field.Type != ScimAttributeType.Complex
                || field.Field.SubAttributes.All(child => child.Mutability != ScimMutability.ReadOnly))
            {
                continue;
            }

            owners.Add((pointer, field));
            priorOwners.TryGetValue(pointer, out var previous);
            retainedOwners.TryGetValue(pointer, out var positions);
            var index = 0;
            foreach (var (prior, current) in ScimFieldWriteAuthorization.Owners(
                field.Field,
                previous,
                value,
                evaluator,
                null,
                pointer,
                positions))
            {
                if (current.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var prefix = field.Field.MultiValued
                    ? pointer + "/" + index++.ToString(CultureInfo.InvariantCulture)
                    : pointer;

                eligibleSlot |= AddReadOnlySlots(field.Field, prefix, prior, current, slots);
            }
        }

        return eligibleSlot;
    }

    private static bool AddReadOnlySlots(
        ScimAttributeDefinition owner,
        string prefix,
        JsonElement prior,
        JsonElement current,
        Dictionary<string, (ScimAttributeDefinition Child, bool Eligible)> slots
    )
    {
        var eligibleSlot = false;
        foreach (var child in owner.SubAttributes)
        {
            if (child.Mutability != ScimMutability.ReadOnly)
            {
                continue;
            }

            var assigned = current.TryGetProperty(child.Name, out var member)
                && !ScimScalarComparison.IsUnassigned(member);

            var eligible = !assigned && (prior.ValueKind != JsonValueKind.Object || child.Required);
            slots.Add(prefix + "/" + child.Name, (child, eligible));
            eligibleSlot |= eligible;
        }

        return eligibleSlot;
    }

    private static void AcceptGeneratedValues(
        ScimResourceTypeDefinition type,
        Dictionary<string, (ScimAttributeDefinition Child, bool Eligible)> slots,
        Dictionary<string, JsonElement> pending,
        IReadOnlyDictionary<string, JsonElement> assignments
    )
    {
        foreach (var (pointer, value) in assignments)
        {
            if (!IsWithinPrivateParent(type, pointer))
            {
                continue;
            }

            if (!slots.TryGetValue(pointer, out var slot))
            {
                throw InvalidServerValues();
            }

            if (slot.Eligible)
            {
                pending.Add(pointer, value);
            }
        }
    }

    private static void AcceptGeneratedChildren(
        Dictionary<string, (ScimAttributeDefinition Child, bool Eligible)> slots,
        Dictionary<string, JsonElement> pending,
        IReadOnlyDictionary<string, JsonElement> assignments
    )
    {
        foreach (var (pointer, value) in assignments)
        {
            if (!slots.TryGetValue(pointer, out var slot)
                || !slot.Eligible
                || !pending.TryAdd(pointer, value))
            {
                throw InvalidServerValues();
            }
        }
    }

    private static void AssignPrivateServerValues(
        ScimResourceTypeDefinition type,
        Dictionary<string, JsonElement> values,
        ScimFilterEvaluator evaluator,
        List<(string Pointer, ScimPrivateFieldPath Field)> owners,
        Dictionary<string, JsonElement> pending,
        HashSet<string> changed
    )
    {
        var binder = new Binder(
            type,
            evaluator: evaluator,
            preserveServerFields: true,
            assignedReferences: evaluator.References,
            serverAssignment: true);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = 0; position < owners.Count; position++)
        {
            var (pointer, field) = owners[position];
            var draft = DraftPrivateServerValues(binder, field, pointer, values[pointer], pending);
            if (draft is null)
            {
                continue;
            }

            try
            {
                values[pointer] = JsonSerializer.SerializeToElement(
                    binder.BindValue(
                        field.Schema,
                        field.Field,
                        JsonSerializer.SerializeToElement(draft),
                        pointer,
                        true));
            }
            catch (ScimProtocolException)
            {
                throw InvalidServerValues();
            }

            changed.Add(field.Schema.Id + ":" + field.AttributePath);
        }
    }

    /// <summary>Copies the private owner value and binds the pending server values into the copy.</summary>
    /// <returns>The changed copy, or null when no pending value applies to the owner.</returns>
    private static JsonNode? DraftPrivateServerValues(
        Binder binder,
        ScimPrivateFieldPath field,
        string pointer,
        JsonElement original,
        Dictionary<string, JsonElement> pending
    )
    {
        JsonNode? draft = null;
        var count = field.Field.MultiValued
            ? original.GetArrayLength()
            : 1;

        for (var index = 0; index < count; index++)
        {
            var prefix = field.Field.MultiValued
                ? pointer + "/" + index.ToString(CultureInfo.InvariantCulture)
                : pointer;

            foreach (var child in field.Field.SubAttributes)
            {
                var path = prefix + "/" + child.Name;
                if (!pending.TryGetValue(path, out var value))
                {
                    continue;
                }

                if (value.ValueKind == JsonValueKind.Undefined)
                {
                    throw InvalidServerValues();
                }

                try
                {
                    var bound = binder.BindValue(field.Schema, child, value, path, true);
                    if (bound is null)
                    {
                        continue;
                    }

                    draft ??= original.Deserialize<JsonNode>()
                        ?? throw new InvalidOperationException("The stored private value is not null.");

                    var owner = field.Field.MultiValued
                        ? draft[index] ?? throw new InvalidOperationException("A stored private element is not null.")
                        : draft;

                    owner[child.Name] = bound;
                }
                catch (ScimProtocolException)
                {
                    throw InvalidServerValues();
                }
            }
        }

        return draft;
    }
}
