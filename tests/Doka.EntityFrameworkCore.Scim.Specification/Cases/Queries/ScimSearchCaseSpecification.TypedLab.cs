using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    /// <summary>
    /// Entries of a schema with fractional, date, binary, reference, boolean and multi-valued complex attributes, below
    /// a service base with a percent-encoded reference collection. Each stage adds entries for one group of cases.
    /// </summary>
    private sealed class TypedLab
    {
        private readonly SearchLab _lab;

        private TypedLab(
            SearchLab lab
        )
        {
            _lab = lab;
        }

        internal List<ScimResourceSnapshot> Snapshots { get; } = [];

        internal List<string> CollisionIds { get; } = [];

        internal string[] SortIds => Snapshots
            .TakeLast(3)
            .Select(IdOf)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal static ScimIdentitySearchRequest Request => new(
            ScimSearchCaseValues.TypedLab.Scope,
            ScimSearchCaseValues.TypedLab.Type,
            null,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null);

        internal ScimIdentitySearchRequest SortRequest => Request with
        {
            Scope = ScimSearchCaseValues.TypedLab.Limited,
            SortBy = "lines.label",
            AllowedIds = SortIds,
            Count = 2,
        };

        internal static ScimFilterEvaluator Oracle => new(
            serviceBase: ScimSearchCaseValues.TypedLab.Scope.ServiceBase,
            referenceTypes: [ScimSearchCaseValues.TypedLab.Type, ScimSearchCaseValues.TypedLab.Target]);

        internal static async Task<TypedLab> StartAsync(
            SearchLab lab
        )
        {
            var typed = new TypedLab(lab);
            foreach (var payload in ScimSearchCaseValues.TypedLab.Entries)
            {
                await typed.CreateAsync(payload);
            }

            return typed;
        }

        internal static string IdOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The entry has no id.");

        internal Task<int> ActivateReferenceRuleAsync() => _lab.Store.ActivateAttributeUniquenessAsync(
            ScimSearchCaseValues.TypedLab.Scope,
            new ScimResourceCatalog([ScimSearchCaseValues.TypedLab.Type, ScimSearchCaseValues.TypedLab.Target]),
            ScimSearchCaseValues.TypedLab.Schema,
            "links.$ref",
            (_, _, _, _) => true,
            _lab.Token);

        /// <summary>Moves the sort bucket of the first link so that its claim no longer matches its key.</summary>
        internal async Task CorruptReferenceSortBucketAsync()
        {
            var targetKey = ScimIdentityReservation.KeyFor(
                ScimSearchCaseValues.TypedLab.Scope.TenantId,
                ScimSearchCaseValues.TypedLab.Scope.SourceId,
                IdOf(Snapshots[0]));

            var changed = await _lab
                .Db
                .Set<ScimAttributeRecord>()
                .Where(row => row.StorageKey == targetKey && row.AttributePath == "links.$ref")
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.ScalarSortBucket, row => row.ScalarSortBucket + 1),
                    _lab.Token);

            if (changed != 1)
            {
                throw new InvalidOperationException("The link of the first entry was not corrupted.");
            }
        }

        /// <summary>Adds entries whose lines differ in labels, amounts and notes.</summary>
        internal async Task AddLineEntriesAsync()
        {
            foreach (var lines in ScimSearchCaseValues.TypedLab.LineEntries)
            {
                await CreateAsync("""{"schemas":["urn:example:2.0:Entry"],"lines":""" + lines + "}");
            }
        }

        /// <summary>Reads every entry under the policy that hides line amounts.</summary>
        internal async Task<List<ScimResourceSnapshot>> ReadLimitedViewsAsync()
        {
            List<ScimResourceSnapshot> views = [];
            foreach (var snapshot in Snapshots)
            {
                views.Add(
                    await _lab.Store.GetAsync(
                        ScimSearchCaseValues.TypedLab.Limited,
                        ScimSearchCaseValues.TypedLab.Type,
                        IdOf(snapshot),
                        _lab.Token)
                    ?? throw new InvalidOperationException("The entry is missing."));
            }

            return views;
        }

        internal Task<ScimResourceSnapshot> SelectZuluAsPrimaryAsync() => _lab.Store.PatchAsync(
            ScimSearchCaseValues.TypedLab.Scope,
            ScimSearchCaseValues.TypedLab.Type,
            SortIds[1],
            ScimPatchParser.Parse(
                ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
                    + """{"op":"replace","path":"lines[label eq \"zulu\"].PRIMARY","value":true}]}"""u8).ToArray(),
                ScimSearchCaseValues.TypedLab.Type),
            null,
            _lab.Token);

        /// <summary>
        /// Adds entries whose labels share a 160 character prefix, two of them equal and one without a label.
        /// </summary>
        internal async Task AddCollisionsAsync()
        {
            var prefix = new string('p', 160);
            foreach (var suffix in new[] { "z", "a", "m", "a" })
            {
                CollisionIds.Add(await CreateLinesAsync(new { label = prefix + suffix }));
            }

            CollisionIds.Add(await CreateLinesAsync(new { note = "assigned" }));
        }

        private async Task<string> CreateLinesAsync(
            object second
        )
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimSearchCaseValues.TypedLab.Schema.Id },
                    lines = new[] { new { amount = 5 }, second },
                });

            var created = await _lab.Store.CreateAsync(
                ScimSearchCaseValues.TypedLab.Scope,
                ScimSearchCaseValues.TypedLab.Type,
                ScimResourceInputValidator.Parse(body, ScimSearchCaseValues.TypedLab.Type),
                _lab.Token);

            return IdOf(created);
        }

        private async Task CreateAsync(
            string payload
        )
        {
            var input = ScimResourceInputValidator.Parse(
                Encoding.UTF8.GetBytes(payload),
                ScimSearchCaseValues.TypedLab.Type);

            Snapshots.Add(
                await _lab.Store.CreateAsync(
                    ScimSearchCaseValues.TypedLab.Scope,
                    ScimSearchCaseValues.TypedLab.Type,
                    input,
                    _lab.Token));
        }
    }
}
