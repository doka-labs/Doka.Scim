using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    private sealed class DepotJourney : IAsyncDisposable
    {
        private readonly string _child;
        private readonly ScimResourceInput _empty;
        private readonly bool _multiValued;
        private readonly ScimResourceTypeDefinition _type;
        private readonly ScimPrivateVault _vault;

        private DepotJourney(
            bool multiValued,
            ScimPrivateVault vault
        )
        {
            _multiValued = multiValued;
            _vault = vault;
            _type = new ScimResourceTypeDefinition(
                "Depot",
                "/Depots",
                new ScimSchemaDefinition(
                    "urn:example:depot",
                    "Depot",
                    [
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "badge",
                            ScimAttributeType.Complex,
                            multiValued: multiValued,
                            mutability: ScimMutability.Immutable,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "code",
                                    ScimAttributeType.Text,
                                    caseExact: false,
                                    mutability: ScimMutability.WriteOnly,
                                    returned: ScimReturned.Never),
                            ]),
                    ]));

            _empty = ScimResourceInputValidator.Parse(
                """{"schemas":["urn:example:depot"],"note":"before"}"""u8.ToArray(),
                _type);

            _child = multiValued
                ? """badge[label eq "A"].code"""
                : "badge.code";
        }

        internal ScimResourceSnapshot Created
        {
            get => field ?? throw new InvalidOperationException("Created is read before the scenario sets it.");
            private set;
        }

        internal ScimResourceSnapshot First
        {
            get => field ?? throw new InvalidOperationException("First is read before the scenario sets it.");
            private set;
        }

        internal ScimResourceSnapshot Pair
        {
            get => field ?? throw new InvalidOperationException("Pair is read before the scenario sets it.");
            private set;
        }

        internal string Id { get; private set; } = string.Empty;
        internal string SecondId { get; private set; } = string.Empty;
        internal byte[] InitialEnvelope { get; private set; } = [];

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<DepotJourney> ArrangeAsync(
            bool multiValued,
            DepotStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new DepotJourney(multiValued, await ScimPrivateVault.OpenAsync(cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal async Task<ScimResourceSnapshot> AddBadgeAsync(
            CancellationToken cancellationToken
        )
        {
            First = await PatchAsync(
                Id,
                [("add", "badge", Badge("fixture-code")), ("replace", _child, "FIXTURE-CODE")],
                cancellationToken);

            InitialEnvelope = await _vault.EnvelopeAsync(cancellationToken);

            return First;
        }

        internal Task<ScimResourceSnapshot> RepeatChildAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            Id,
            [("replace", _child, "FiXtUrE-CoDe"), ("replace", _child, "fixture-code")],
            cancellationToken);

        internal Task<ScimResourceSnapshot> RepeatWholeBadgeAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(Id, [("replace", "badge", Badge("FIXTURE-CODE"))], cancellationToken);

        internal Task<ScimResourceSnapshot> ChangeWholeBadgeAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            Id,
            [("replace", "badge", Badge("fixture-other")), ("replace", "badge", Badge("fixture-code"))],
            cancellationToken);

        internal Task<ScimResourceSnapshot> ChangeSelectedBadgeAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            Id,
            [
                ("replace", """badge[label eq "A"]""", new
                {
                    label = "A",
                    code = "fixture-other",
                }),
            ],
            cancellationToken);

        internal Task<ScimResourceSnapshot> ChangeChildAfterNoteAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            Id,
            [("replace", "note", "after"), ("replace", _child, "fixture-other"), ("replace", _child, "fixture-code")],
            cancellationToken);

        internal Task<ScimResourceSnapshot> OverrideAddedBadgeAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            SecondId,
            [("add", "badge", Badge("fixture-first")), ("replace", _child, "fixture-other")],
            cancellationToken);

        internal Task<ScimResourceSnapshot> AssignChildLateAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            SecondId,
            [("add", "badge", Badge(null)), ("replace", _child, "fixture-late")],
            cancellationToken);

        internal Task<ScimResourceSnapshot> RepeatSecondOwnerAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(SecondId, [("replace", """badge[label eq "B"].code""", "FIXTURE-RIGHT")], cancellationToken);

        internal Task<ScimResourceSnapshot> ExchangeOwnersAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(SecondId, [("replace", """badge[label eq "B"].code""", "fixture-left")], cancellationToken);

        internal Task<byte[]> EnvelopeAsync(
            CancellationToken cancellationToken
        ) => _vault.EnvelopeAsync(cancellationToken);

        internal Task<int> JournalCountAsync(
            CancellationToken cancellationToken
        ) => _vault.JournalCountAsync(cancellationToken);

        internal Task<int> PrivateRowCountAsync(
            CancellationToken cancellationToken
        ) => _vault
            .Db
            .Set<ScimPrivateAttributeRecord>()
            .CountAsync(cancellationToken);

        internal Task<ScimResourceSnapshot?> GetAsync(
            string id,
            CancellationToken cancellationToken
        ) => _vault.Writer.GetAsync(s_scope, _type, id, cancellationToken);

        private async Task ReplayAsync(
            DepotStep before,
            CancellationToken cancellationToken
        )
        {
            Created = await _vault.Writer.CreateAsync(s_scope, _type, _empty, cancellationToken);
            Id = ScimSqliteInventory.IdOf(Created);
            if (before == DepotStep.AddBadge)
            {
                return;
            }

            await AddBadgeAsync(cancellationToken);
            if (before == DepotStep.RepeatChild)
            {
                return;
            }

            await RepeatChildAsync(cancellationToken);
            if (before == DepotStep.RepeatWholeBadge)
            {
                return;
            }

            await RepeatWholeBadgeAsync(cancellationToken);
            if (before == DepotStep.ChangeWholeBadge)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => ChangeWholeBadgeAsync(cancellationToken));
            if (before == DepotStep.ChangeSelectedBadge)
            {
                return;
            }

            if (_multiValued)
            {
                await ScimSqliteInventory.ArrangeRefusalAsync(() => ChangeSelectedBadgeAsync(cancellationToken));
            }

            if (before == DepotStep.ChangeChildAfterNote)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => ChangeChildAfterNoteAsync(cancellationToken));
            var second = await _vault.Writer.CreateAsync(s_scope, _type, _empty, cancellationToken);
            SecondId = ScimSqliteInventory.IdOf(second);
            if (before == DepotStep.OverrideAddedBadge)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => OverrideAddedBadgeAsync(cancellationToken));
            if (before == DepotStep.AssignChildLate)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => AssignChildLateAsync(cancellationToken));
            Pair = await PatchAsync(
                SecondId,
                [
                    ("add", "badge", new[]
                    {
                        new
                        {
                            label = "A",
                            code = "fixture-left",
                        },
                        new
                        {
                            label = "B",
                            code = "fixture-right",
                        },
                    }),
                ],
                cancellationToken);

            if (before == DepotStep.RepeatSecondOwner)
            {
                return;
            }

            await RepeatSecondOwnerAsync(cancellationToken);
        }

        private object Badge(
            string? code
        )
        {
            var badge = new Dictionary<string, string> { ["label"] = "A" };
            if (code is not null)
            {
                badge.Add("code", code);
            }

            return _multiValued
                ? new[] { badge }
                : badge;
        }

        private Task<ScimResourceSnapshot> PatchAsync(
            string resourceId,
            (string Op, string Path, object Value)[] edits,
            CancellationToken cancellationToken
        ) => _vault.Writer.PatchAsync(
            s_scope,
            _type,
            resourceId,
            ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = s_patchSchemas,
                        Operations = edits.Select(e => new
                        {
                            op = e.Op,
                            path = e.Path,
                            value = e.Value,
                        }),
                    }),
                _type),
            null,
            cancellationToken);
    }
}
