namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    /// <summary>
    /// Group members whose type must name an authorized reference type: two user types whose names differ only in
    /// case, and groups whose member type is case-exact or not; each arrangement works in a source of its own.
    /// </summary>
    private sealed class MemberTypeLab : IAsyncDisposable
    {
        private readonly DbConnection _connection;

        private MemberTypeLab(
            DbConnection connection,
            DbContext db
        )
        {
            _connection = connection;
            Db = db;
            Store = CreateStore(db);
            Search = new EfScimIdentitySearch<DbContext>(db, new ScimUserNamePreparation());
        }

        private DbContext Db { get; }

        internal EfScimStore<DbContext> Store { get; }

        internal EfScimIdentitySearch<DbContext> Search { get; }

        internal ScimProvisioningScope CurrentScope { get; private set; } = ScimMembershipValues.MemberTypeLab.Enabled;

        private ScimResourceTypeDefinition MemberGroup { get; set; } = ScimMembershipValues.Group;

        internal string UpperId { get; private set; } = string.Empty;

        internal string LowerId { get; private set; } = string.Empty;

        internal string StaffGroup { get; private set; } = string.Empty;

        internal string GuestGroup { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<MemberTypeLab> StartAsync(
            ScimTestDatabase database
        )
        {
            var connection = await OpenAsync(database);

            return new MemberTypeLab(connection, Context(database, connection));
        }

        /// <summary>
        /// A group type whose members may reference both badge types, with a case-exact member type or not.
        /// </summary>
        private static ScimResourceTypeDefinition BadgeGroup(
            bool strict
        )
        {
            var definition = ScimIdentitySchemas.Group;
            var fields = definition.Attributes.Select(field => field.Name != "members"
                ? field
                : new ScimAttributeDefinition(
                    field.Name,
                    field.Type,
                    multiValued: true,
                    subAttributes: field.SubAttributes.Select(child => child.Name switch
                    {
                        "$ref" => new ScimAttributeDefinition(
                            child.Name,
                            child.Type,
                            caseExact: child.CaseExact,
                            mutability: child.Mutability,
                            referenceTypes: ["Badge", "badge"]),
                        "type" => new ScimAttributeDefinition(
                            child.Name,
                            child.Type,
                            caseExact: strict,
                            mutability: child.Mutability),
                        _ => child,
                    })));

            return new ScimResourceTypeDefinition(
                "Group",
                "/GroupLinks",
                new ScimSchemaDefinition(definition.Id, definition.Name, fields));
        }

        internal async Task<int> CountAsync<T>()
            where T : class => await Db
            .Set<T>()
            .CountAsync(TestCancellationToken);

        /// <summary>Creates a parent of the given type with one member.</summary>
        internal Task<ScimResourceSnapshot> CreateParentAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string memberId
        )
        {
            var input = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    displayName = "parent",
                    members = new[] { new { value = memberId } },
                });

            return Store.CreateAsync(scope, type, ScimResourceInputValidator.Parse(input, type), TestCancellationToken);
        }

        internal async Task<Exception?> TryCreateParentAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string memberId
        ) => await Record.ExceptionAsync(() => CreateParentAsync(scope, type, memberId));

        /// <summary>
        /// Creates a user of each badge type in a source whose groups ignore the case of member types.
        /// </summary>
        internal async Task ArrangeCaseTypesAsync()
        {
            MemberGroup = BadgeGroup(false);
            CurrentScope = new ScimProvisioningScope(
                "tenant",
                "case-source",
                "actor",
                referenceTypes:
                [ScimMembershipValues.MemberTypeLab.Upper, ScimMembershipValues.MemberTypeLab.Lower, MemberGroup]);

            UpperId = await MakeUserAsync(ScimMembershipValues.MemberTypeLab.Upper, "staff");
            LowerId = await MakeUserAsync(ScimMembershipValues.MemberTypeLab.Lower, "guest");
        }

        /// <summary>
        /// Switches to a source with only the upper badge type and a group type of the given strictness.
        /// </summary>
        internal void UseStrictness(
            bool strict
        )
        {
            MemberGroup = BadgeGroup(strict);
            CurrentScope = new ScimProvisioningScope(
                "tenant",
                new Dictionary<bool, string>
                {
                    [false] = "case-unique",
                    [true] = "case-exact",
                }[strict],
                "actor",
                referenceTypes: [ScimMembershipValues.MemberTypeLab.Upper, MemberGroup]);
        }

        /// <summary>Creates a staff group and a guest group in a source whose member types are case-exact.</summary>
        internal async Task ArrangeTypeKeysAsync()
        {
            MemberGroup = BadgeGroup(true);
            CurrentScope = new ScimProvisioningScope(
                "tenant",
                "type-keys",
                "actor",
                referenceTypes:
                [ScimMembershipValues.MemberTypeLab.Upper, ScimMembershipValues.MemberTypeLab.Lower, MemberGroup]);

            UpperId = await MakeUserAsync(ScimMembershipValues.MemberTypeLab.Upper, "staff");
            LowerId = await MakeUserAsync(ScimMembershipValues.MemberTypeLab.Lower, "guest");
            StaffGroup = Id(await MakeGroupAsync(UpperId, ScimMembershipValues.MemberTypeLab.Upper.Name, null));
            GuestGroup = Id(await MakeGroupAsync(LowerId, ScimMembershipValues.MemberTypeLab.Lower.Name, null));
        }

        internal async Task<string> MakeUserAsync(
            ScimResourceTypeDefinition type,
            string name
        ) => Id(await Store.CreateAsync(CurrentScope, type, UserInput(type, name), TestCancellationToken));

        internal Task<ScimResourceSnapshot> MakeGroupAsync(
            string id,
            string typeName,
            string? reference
        )
        {
            var member = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["value"] = id,
                ["type"] = typeName,
            };

            if (reference is not null)
            {
                member.Add("$ref", reference);
            }

            var input = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { MemberGroup.BaseSchema.Id },
                    displayName = "recipient",
                    members = new[] { member },
                });

            return Store.CreateAsync(
                CurrentScope,
                MemberGroup,
                ScimResourceInputValidator.Parse(input, MemberGroup),
                TestCancellationToken);
        }

        internal async Task<Exception?> TryMakeGroupAsync(
            string id,
            string typeName,
            string? reference
        ) => await Record.ExceptionAsync(() => MakeGroupAsync(id, typeName, reference));

        /// <summary>Searches the groups of the current source.</summary>
        internal Task<ScimIdentityPage> QueryAsync(
            string? text,
            string? sort = null,
            int count = 10,
            ScimSearchPosition? after = null,
            string[]? ids = null
        )
        {
            ScimFilter? filter = null;
            if (text is not null
                && !ScimFilterParser.TryParse(text, out filter, out _))
            {
                throw new InvalidOperationException("The filter does not parse.");
            }

            return Search.SearchAsync(
                new ScimIdentitySearchRequest(
                    CurrentScope,
                    MemberGroup,
                    filter,
                    sort,
                    false,
                    1,
                    count,
                    true,
                    after,
                    (_, _) => true,
                    ids),
                TestCancellationToken);
        }

        /// <summary>A search request for every resource of a badge type in the current source.</summary>
        internal ScimIdentitySearchRequest BadgeRequest(
            ScimResourceTypeDefinition type
        ) => new(
            CurrentScope,
            type,
            null,
            "id",
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null);

        internal static ScimResourceInput UserInput(
            ScimResourceTypeDefinition type,
            string name
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    userName = name,
                }),
            type);

        private static string Id(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The resource has no id.");
    }
}
