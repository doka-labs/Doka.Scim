namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    /// <summary>
    /// A parent group named <c>before</c> with a child group and a direct and a removed member, a namesake group, and
    /// a journal policy that captures the group displays of users. The custom variant uses an Employee collection
    /// and a team collection that references it.
    /// </summary>
    private sealed class JournalViewLab : IAsyncDisposable
    {
        private static readonly Dictionary<bool, Func<Variant>> s_variants = new()
        {
            [false] = () => new Variant(
                ScimIdentityResourceTypes.User,
                ScimIdentityResourceTypes.Group,
                new ScimProvisioningScope("membership-journal", "feed", "actor")),
            [true] = CustomVariant,
        };

        private readonly DbContext _db;

        private readonly DbContextOptions _options;
        private readonly EfScimStore<DbContext> _store;

        private JournalViewLab(
            DbContextOptions options,
            bool custom
        )
        {
            _options = options;
            var variant = s_variants[custom]();
            UserType = variant.UserType;
            GroupType = variant.GroupType;
            ViewScope = variant.ViewScope;
            _db = new DbContext(options);
            _store = new EfScimStore<DbContext>(
                _db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                journalPolicy: new DisplayPolicy(UserType));
        }

        internal ScimResourceTypeDefinition UserType { get; }

        internal ScimResourceTypeDefinition GroupType { get; }

        internal ScimProvisioningScope ViewScope { get; }

        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        public async ValueTask DisposeAsync() => await _db.DisposeAsync();

        internal static async Task<JournalViewLab> StartAsync(
            DbContextOptions options,
            bool custom
        )
        {
            var lab = new JournalViewLab(options, custom);
            foreach (var name in new[] { "removed", "indirect", "retained" })
            {
                lab.Ids[name] = await lab.CreateUserAsync(name);
            }

            lab.Ids["child"] = await lab.CreateGroupAsync("child", "indirect", "retained");
            lab.Ids["namesake"] = await lab.CreateGroupAsync("before", "retained");
            lab.Ids["parent"] = await lab.CreateGroupAsync("before", "child", "indirect", "removed");

            return lab;
        }

        /// <summary>Renames the parent to <c>after</c> and keeps only the child group as its member.</summary>
        internal Task<ScimResourceSnapshot> RenameParentAsync() => _store.ReplaceAsync(
            ViewScope,
            GroupType,
            Ids["parent"],
            InputBody("after", "child"),
            null,
            TestCancellationToken);

        internal async Task<ScimResourceSnapshot> ReadUserAsync(
            string role
        )
        {
            await using var reader = new DbContext(_options);

            return await new EfScimStore<DbContext>(reader, new ScimUserNamePreparation(), TimeProvider.System, [])
                    .GetAsync(ViewScope, UserType, Ids[role], TestCancellationToken)
                ?? throw new InvalidOperationException("The user of the case is missing.");
        }

        /// <summary>Reads the membership entries of the latest operation on the parent, keyed by user.</summary>
        internal async Task<Dictionary<string, ScimJournalEntry>> ReadJournalAsync()
        {
            await using var reader = new DbContext(_options);
            var tenant = ViewScope.TenantId;
            var source = ViewScope.SourceId;
            var parent = Ids["parent"];
            var revisions = reader
                .Set<ScimJournalEntry>()
                .Where(row => row.TenantId == tenant && row.SourceId == source);

            var operation = await revisions
                .Where(row => row.ResourceId == parent)
                .OrderByDescending(row => row.Revision)
                .Select(row => row.OperationId)
                .FirstAsync(TestCancellationToken);

            return await revisions
                .Where(row => row.OperationId == operation && row.Operation == "membership")
                .ToDictionaryAsync(row => row.ResourceId, TestCancellationToken);
        }

        /// <summary>Returns the group displays of a user as the journal records them.</summary>
        internal static JsonElement Displays(
            ScimResourceSnapshot snapshot
        ) => JsonSerializer.SerializeToElement(
            snapshot.Resource.TryGetProperty("groups", out var groups)
                ? groups
                    .EnumerateArray()
                    .Select(item => item
                        .GetProperty("display")
                        .GetString())

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()
                : null);

        internal static JsonElement Link(
            ScimResourceSnapshot snapshot,
            string groupId
        ) => snapshot
            .Resource
            .GetProperty("groups")
            .EnumerateArray()
            .Single(item => item
                    .GetProperty("value")
                    .GetString()
                == groupId);

        private static Variant CustomVariant()
        {
            var user = new ScimResourceTypeDefinition("Employee", "/Staff", ScimIdentitySchemas.User);
            var standard = ScimIdentityResourceTypes.Group;
            var fields = standard
                .BaseSchema
                .Attributes
                .Select(field => field.Name != "members"
                    ? field
                    : new ScimAttributeDefinition(
                        field.Name,
                        field.Type,
                        multiValued: true,
                        subAttributes: field
                            .SubAttributes
                            .Select(child => child.Name != "$ref"
                                ? child
                                : new ScimAttributeDefinition(
                                    child.Name,
                                    child.Type,
                                    caseExact: child.CaseExact,
                                    mutability: child.Mutability,
                                    referenceTypes: ["Employee", "Group"]))
                            .ToArray()))
                .ToArray();

            var group = new ScimResourceTypeDefinition(
                "Group",
                "/Teams",
                new ScimSchemaDefinition(standard.BaseSchema.Id, standard.BaseSchema.Name, fields));

            return new Variant(
                user,
                group,
                new ScimProvisioningScope("membership-journal", "staff", "actor", referenceTypes: [user, group]));
        }

        private async Task<string> CreateUserAsync(
            string name
        )
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { UserType.BaseSchema.Id },
                    userName = name,
                });

            var created = await _store.CreateAsync(
                ViewScope,
                UserType,
                ScimResourceInputValidator.Parse(body, UserType),
                TestCancellationToken);

            return IdOf(created);
        }

        private async Task<string> CreateGroupAsync(
            string name,
            params string[] memberRoles
        ) => IdOf(await _store.CreateAsync(ViewScope, GroupType, InputBody(name, memberRoles), TestCancellationToken));

        private ScimResourceInput InputBody(
            string name,
            params string[] memberRoles
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { GroupType.BaseSchema.Id },
                    displayName = name,
                    members = memberRoles
                        .Select(role => new { value = Ids[role] })
                        .ToArray(),
                }),
            GroupType);

        private static string IdOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The resource of the case has no id.");
    }

    private sealed record Variant(
        ScimResourceTypeDefinition UserType,
        ScimResourceTypeDefinition GroupType,
        ScimProvisioningScope ViewScope
    );

    /// <summary>Captures the group displays of the subject type in the journal.</summary>
    private sealed class DisplayPolicy : ScimJournalPolicy
    {
        private readonly ScimResourceTypeDefinition _subjectType;

        public DisplayPolicy(
            ScimResourceTypeDefinition subjectType
        )
        {
            _subjectType = subjectType;
        }

        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => type == _subjectType && path == "groups.display";
    }
}
