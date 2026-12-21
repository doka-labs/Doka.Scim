namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private AttributeGeneration? Generators(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        JsonElement draft,
        CancellationToken cancellationToken
    ) => _attributeGenerators.Length == 0
        ? null
        : new AttributeGeneration(this, scope, type, resourceId, draft, cancellationToken);

    private static async ValueTask<(JsonElement Fields, ImmutableArray<ScimWriteOnlyInput> Private, bool Generated)>
        AssignReadOnlyAttributesAsync(
            ScimResourceTypeDefinition type,
            JsonElement submitted,
            Func<string, bool> hasProtectedValue,
            ScimFilterEvaluator evaluator,
            AttributeGeneration? generation,
            bool fillMissingOnly = false,
            IReadOnlySet<string>? newOwnerPaths = null
        )
    {
        if (generation is null)
        {
            ScimResourceInputValidator.ValidateServerValues(type, submitted, hasProtectedValue, evaluator);
            return (submitted, [], false);
        }

        var assignments = await generation
            .GeneralAsync()
            .ConfigureAwait(false);

        var generated = ScimResourceInputValidator.ApplyProtectedServerValues(
            type,
            submitted,
            assignments,
            hasProtectedValue,
            evaluator,
            fillMissingOnly,
            newOwnerPaths);

        return (generated.WritableAttributes, generated.GetWriteOnlyValues(), assignments.Count > 0);
    }

    private static ScimProtocolException InvalidGenerator() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The configured generators returned invalid custom read-only assignments.");

    private sealed class AttributeGeneration
    {
        // WHY: The generation callbacks of the private credential store carry no token, so the generation keeps the
        // token of the write that created it.
        private readonly CancellationToken _cancellationToken;
        private readonly JsonElement _draft;
        private readonly string _resourceId;
        private readonly ScimProvisioningScope _scope;
        private readonly EfScimStore<TContext> _store;
        private readonly ScimResourceTypeDefinition _type;
        private IReadOnlyDictionary<string, JsonElement>? _assignments;
        private JsonElement? _ordinary;

        public AttributeGeneration(
            EfScimStore<TContext> store,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement draft,
            CancellationToken cancellationToken
        )
        {
            _store = store;
            _scope = scope;
            _type = type;
            _resourceId = resourceId;
            _draft = draft;
            _cancellationToken = cancellationToken;
        }

        internal bool WasInvoked => _assignments is not null;

        internal async Task<IReadOnlyDictionary<string, JsonElement>> GeneralAsync() => _assignments ??=
            await CollectAsync(null, _cancellationToken)
                .ConfigureAwait(false);

        internal Task<IReadOnlyDictionary<string, JsonElement>> PrivateAsync(
            IReadOnlyList<string> targets
        ) => CollectAsync(targets, _cancellationToken);

        private async Task<IReadOnlyDictionary<string, JsonElement>> CollectAsync(
            IReadOnlyList<string>? targets,
            CancellationToken cancellationToken
        )
        {
            _ordinary ??= ScimDeviceCredentialStore.ForOrdinaryConsumers(_type, new ScimResourceSnapshot(_draft, 1))
                .Resource;

            var allowed = targets?.ToHashSet(StringComparer.Ordinal);
            var assignments = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var generator in _store._attributeGenerators)
            {
                try
                {
                    var supplied = targets is null
                        ? await generator
                            .GenerateAsync(
                                _store._context,
                                _scope,
                                _type,
                                _resourceId,
                                _ordinary.Value,
                                cancellationToken)
                            .ConfigureAwait(false)
                        : await generator
                            .GeneratePrivateChildrenAsync(
                                _store._context,
                                _scope,
                                _type,
                                _resourceId,
                                _ordinary.Value,
                                targets,
                                cancellationToken)
                            .ConfigureAwait(false);

                    if (supplied is null)
                    {
                        throw InvalidGenerator();
                    }

                    foreach (var (pointer, value) in supplied)
                    {
                        if (string.IsNullOrEmpty(pointer)
                            || allowed?.Contains(pointer) == false
                            || !assignments.TryAdd(pointer, value))
                        {
                            throw InvalidGenerator();
                        }
                    }
                }
                catch (Exception error) when (error is not (OperationCanceledException
                    or OutOfMemoryException
                    or DbException))
                {
                    throw InvalidGenerator();
                }
            }

            return assignments;
        }
    }
}
