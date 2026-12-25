namespace Doka.Scim.Protocol.Resources;

public static partial class ScimJsonDuplicateResolution
{
    /// <summary>Writes one input document again while it drops the duplicate members that a choice resolves.</summary>
    /// <remarks>
    ///     WHY: The traversal is an explicit stack instead of recursion so that the input depth limit, not the call
    ///     stack, bounds the work. The run type keeps the writer, the stack and the resolution count together.
    /// </remarks>
    private sealed class Rewrite
    {
        private readonly HashSet<string> _ancestors;
        private readonly int _maximumPatchOperations;
        private readonly Action<int?>? _observeRemoval;
        private readonly ScimFilterLimits _patchPathLimits;
        private readonly Stack<Visit> _pending = new();
        private readonly Func<int, string, ScimResourceTypeDefinition?>? _resolveAlias;
        private readonly ImmutableDictionary<string, ScimDuplicateChoice> _rules;
        private readonly Shape _shape;
        private readonly IReadOnlyList<ScimResourceTypeDefinition> _types;
        private readonly Utf8JsonWriter _writer;

        internal Rewrite(
            Utf8JsonWriter writer,
            Shape shape,
            ImmutableDictionary<string, ScimDuplicateChoice> rules,
            HashSet<string> ancestors,
            IReadOnlyList<ScimResourceTypeDefinition> types,
            ScimFilterLimits patchPathLimits,
            int maximumPatchOperations,
            Action<int?>? observeRemoval,
            Func<int, string, ScimResourceTypeDefinition?>? resolveAlias
        )
        {
            _writer = writer;
            _shape = shape;
            _rules = rules;
            _ancestors = ancestors;
            _types = types;
            _patchPathLimits = patchPathLimits;
            _maximumPatchOperations = maximumPatchOperations;
            _observeRemoval = observeRemoval;
            _resolveAlias = resolveAlias;
        }

        /// <summary>Gets the number of duplicate members the rewrite dropped.</summary>
        internal int Resolved { get; private set; }

        internal void Run(
            JsonElement root,
            Context context
        )
        {
            _pending.Push(new Visit(root, context, ""));
            while (_pending.TryPop(out var item))
            {
                if (item.End == JsonTokenType.EndObject)
                {
                    _writer.WriteEndObject();
                }
                else if (item.End == JsonTokenType.EndArray)
                {
                    ContinueArray(item);
                }
                else
                {
                    WriteValue(item);
                }
            }
        }

        private void ContinueArray(
            Visit item
        )
        {
            var elements = item.Elements;
            if (!elements.MoveNext())
            {
                _writer.WriteEndArray();
                return;
            }

            _pending.Push(
                item with
                {
                    Elements = elements,
                    NextIndex = item.NextIndex + 1,
                });

            _pending.Push(
                new Visit(
                    elements.Current,
                    item.Context,
                    item.Path + "/*",
                    BulkIndex: _shape == Shape.Bulk && item.Path == "/Operations"
                        ? item.NextIndex
                        : item.BulkIndex));
        }

        private void WriteValue(
            Visit item
        )
        {
            if (item.Name is not null)
            {
                _writer.WritePropertyName(item.Name);
            }

            if (item.Context.Form == Shape.Opaque
                || !_ancestors.Contains(item.Path))
            {
                item.Value.WriteTo(_writer);
                return;
            }

            if (item.Value.ValueKind == JsonValueKind.Array)
            {
                _writer.WriteStartArray();
                _pending.Push(
                    item with
                    {
                        End = JsonTokenType.EndArray,
                        Elements = item.Value.EnumerateArray(),
                    });

                return;
            }

            if (item.Value.ValueKind != JsonValueKind.Object)
            {
                item.Value.WriteTo(_writer);
                return;
            }

            if (_shape == Shape.Bulk
                && item.Context.Form == Shape.Patch
                && ScimJsonInput.CountOperations(item.Value) > _maximumPatchOperations)
            {
                // WHY: Keep an over-budget PATCH intact for its own Bulk failure before any individual mutation.
                item.Value.WriteTo(_writer);

                return;
            }

            WriteObject(item);
        }

        private void WriteObject(
            Visit item
        )
        {
            _writer.WriteStartObject();
            _pending.Push(item with { End = JsonTokenType.EndObject });
            List<Member> members = [];
            var selected = new Dictionary<string, int>(StringComparer.Ordinal);
            HashSet<int> omitted = [];
            SelectMembers(item, _rules, members, selected, omitted);
            for (var i = members.Count - 1; i >= 0; i--)
            {
                if (omitted.Contains(i))
                {
                    continue;
                }

                var member = members[i];
                var child = member.Child;
                var path = member.Path;
                if (item.Context.Form == Shape.BulkOperation
                    && member.Name == ScimMessageMembers.Data
                    && Text(members, selected, ScimMessageMembers.Path) is { } route
                    && ScimBulkRequest.IsServicePath(route)
                    && Text(members, selected, ScimMessageMembers.Method) is { } action)
                {
                    (child, path) = DescribeBulkData(item, child, path, route, action);
                }

                if (item.Context.Form == Shape.PatchOperation
                    && member.Name == ScimMessageMembers.Value
                    && item.Context.Type is { } type)
                {
                    (child, path) = DescribePatchValue(type, path, Text(members, selected, ScimMessageMembers.Path));
                }

                _pending.Push(
                    new Visit(member.Property.Value, child, path, member.Property.Name, BulkIndex: item.BulkIndex));
            }
        }

        /// <summary>Records each member in input order and marks the duplicates that a choice drops.</summary>
        /// <param name="item">The object being written.</param>
        /// <param name="choices">The duplicate choices by canonical path.</param>
        /// <param name="members">Receives every member in input order.</param>
        /// <param name="selected">Receives the position of the retained member for each canonical name.</param>
        /// <param name="omitted">Receives the positions of the dropped members.</param>
        private void SelectMembers(
            Visit item,
            ImmutableDictionary<string, ScimDuplicateChoice> choices,
            List<Member> members,
            Dictionary<string, int> selected,
            HashSet<int> omitted
        )
        {
            foreach (var property in item.Value.EnumerateObject())
            {
                var (name, child) = Describe(item.Context, property.Name, _patchPathLimits);
                var path = item.Path + "/" + Escape(name);
                if (selected.TryGetValue(name, out var previous)
                    && choices.TryGetValue(path, out var choice))
                {
                    if (choice is not (ScimDuplicateChoice.First or ScimDuplicateChoice.Last))
                    {
                        throw new ArgumentException("Unknown duplicate choice.", nameof(choices));
                    }

                    omitted.Add(
                        choice == ScimDuplicateChoice.First
                            ? members.Count
                            : previous);

                    Resolved++;
                    _observeRemoval?.Invoke(item.BulkIndex);
                    if (choice == ScimDuplicateChoice.Last)
                    {
                        selected[name] = members.Count;
                    }
                }
                else
                {
                    selected[name] = members.Count;
                }

                members.Add(new Member(property, name, path, child));
            }
        }

        private (Context Child, string Path) DescribeBulkData(
            Visit item,
            Context child,
            string path,
            string route,
            string action
        )
        {
            var resource = ScimBulkRequest.ResolveTarget(action, route, _types, out _);
            if (resource is null
                && item.BulkIndex is { } index
                && action is ScimHttpMethods.Put or ScimHttpMethods.Patch
                && ScimBulkRequest.IsSubjectPath(route))
            {
                if (_ancestors.Contains(path + "/" + action))
                {
                    resource = _resolveAlias?.Invoke(index, action);
                }

                if (resource is null)
                {
                    child = new Context(Shape.Opaque);
                }
            }

            if (resource is null
                || action is not (ScimHttpMethods.Post or ScimHttpMethods.Put or ScimHttpMethods.Patch))
            {
                return (child, path);
            }

            var form = action == ScimHttpMethods.Patch
                ? Shape.Patch
                : Shape.Resource;

            return (new Context(form, resource), path + "/" + action + resource.Endpoint);
        }

        private (Context Child, string Path) DescribePatchValue(
            ScimResourceTypeDefinition type,
            string path,
            string? target
        )
        {
            if (target is null)
            {
                return (new Context(Shape.Assignments, type), path);
            }

            try
            {
                var field = ScimPatchPathResolver.Resolve(target, type, _patchPathLimits, true);
                var child = new Context(
                    Shape.Resource,
                    type,
                    type.Extensions.FirstOrDefault(e => e.Schema.Id == field.SchemaId)
                        ?.Schema
                    ?? type.BaseSchema,
                    field.Child ?? field.Parent);

                var suffix = field.Child is null
                    ? ""
                    : "." + field.Child.Name;

                return (child, path + "/" + Escape(field.SchemaId + ":" + field.Parent.Name + suffix));
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.BadRequest)
            {
                return (new Context(Shape.Raw), path);
            }
        }

        private static string? Text(
            List<Member> members,
            Dictionary<string, int> selected,
            string name
        ) => selected.TryGetValue(name, out var index)
            && members[index].Property.Value.ValueKind == JsonValueKind.String
                ? members[index]
                    .Property
                    .Value
                    .GetString()
                : null;
    }
}
