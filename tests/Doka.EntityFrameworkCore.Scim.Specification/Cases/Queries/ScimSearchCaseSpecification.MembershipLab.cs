namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    /// <summary>
    /// Users alpha and beta in an inner group, alpha by value and beta by a relative reference, and an outer group
    /// that contains the inner group. Further stages add an aliased site collection and groups for member sorting.
    /// </summary>
    private sealed class MembershipLab
    {
        private readonly SearchLab _lab;

        private MembershipLab(
            SearchLab lab
        )
        {
            _lab = lab;
        }

        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        internal string MemberRef => "Groups/" + Ids["unit"];

        /// <summary>Gets the groups of the inner group visible to a reader related only to alpha.</summary>
        internal ScimIdentitySearchRequest Allowed => Request(Related("alpha"), ScimIdentityResourceTypes.Group) with
        {
            AllowedIds = [Ids["inner"]],
        };

        internal ScimIdentitySearchRequest AliasRequest => Allowed with
        {
            Scope = ScimSearchCaseValues.MembershipLab.AliasScope,
            ResourceType = ScimSearchCaseValues.MembershipLab.SiteType,
            AllowedIds = null,
            Filter = Parse("members[display eq \"Nested unit\"]"),
            SortBy = "members.display",
        };

        /// <summary>Gets the sort by member display over three groups whose member references are unreadable.</summary>
        internal ScimIdentitySearchRequest VisibleEdges => Allowed with
        {
            Scope = ScimSearchCaseValues.MembershipLab.Scope,
            AllowedIds = [Ids["hidden-first"], Ids["bravo"], Ids["missing-first"]],
            SortBy = "members.display",
            CanReadField = (_, path) => path is not ("members.$ref" or "members.type"),
        };

        internal static ScimIdentitySearchRequest Request(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type
        ) => new(
            scope,
            type,
            null,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null);

        internal static async Task<MembershipLab> StartAsync(
            SearchLab lab
        )
        {
            var membership = new MembershipLab(lab);
            foreach (var name in new[] { "alpha", "beta" })
            {
                membership.Ids[name] = (await lab.Store.CreateUserAsync(
                    ScimSearchCaseValues.MembershipLab.Scope,
                    new ScimUserCreate(name),
                    lab.Token)).Id;
            }

            membership.Ids["inner"] = await membership.MakeGroupAsync(
                "inner",
                new
                {
                    value = membership.Ids["alpha"],
                    display = "One",
                    type = "User",
                },
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["$ref"] = "../v3/Users/" + membership.Ids["beta"],
                    ["display"] = "Two",
                });

            membership.Ids["outer"] = await membership.MakeGroupAsync("outer", new { value = membership.Ids["inner"] });

            return membership;
        }

        internal ScimProvisioningScope Related(
            params string[] roles
        ) => new(
            ScimSearchCaseValues.MembershipLab.Scope.TenantId,
            ScimSearchCaseValues.MembershipLab.Scope.SourceId,
            ScimSearchCaseValues.MembershipLab.Scope.ActorId,
            serviceBase: ScimSearchCaseValues.MembershipLab.Scope.ServiceBase,
            relatedIds: roles
                .Select(role => Ids[role])
                .ToArray());

        /// <summary>Replaces the placeholders of a filter template with the ids of their roles.</summary>
        internal string Fill(
            string template
        ) => Ids.Aggregate(
            template.Replace(
                "{ALPHA}",
                Ids["alpha"]
                    .ToUpperInvariant(),
                StringComparison.Ordinal),
            (text, id) => text.Replace("{" + id.Key + "}", id.Value, StringComparison.Ordinal));

        internal async Task<List<ScimResourceSnapshot>> ReadAsync(
            ScimResourceTypeDefinition type,
            params string[] roles
        )
        {
            List<ScimResourceSnapshot> snapshots = [];
            foreach (var role in roles)
            {
                snapshots.Add(
                    await _lab.Store.GetAsync(ScimSearchCaseValues.MembershipLab.Scope, type, Ids[role], _lab.Token)
                    ?? throw new InvalidOperationException("The resource of the case is missing."));
            }

            return snapshots;
        }

        /// <summary>Creates a site whose member is a group referenced relative to the collection of groups.</summary>
        internal async Task<ScimResourceSnapshot> CreateSiteAsync()
        {
            Ids["unit"] = (await _lab.Store.CreateGroupAsync(
                ScimSearchCaseValues.MembershipLab.AliasScope,
                new ScimGroupCreate("Inner"),
                _lab.Token)).Id;

            var siteData = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimSearchCaseValues.MembershipLab.SiteType.BaseSchema.Id },
                    displayName = "Office",
                    members = new[]
                    {
                        new Dictionary<string, string>
                        {
                            ["value"] = Ids["unit"],
                            ["type"] = "Group",
                            ["display"] = "Nested unit",
                            ["$ref"] = MemberRef,
                        },
                    },
                });

            var site = await _lab.Store.CreateAsync(
                ScimSearchCaseValues.MembershipLab.AliasScope,
                ScimSearchCaseValues.MembershipLab.SiteType,
                ScimResourceInputValidator.Parse(siteData, ScimSearchCaseValues.MembershipLab.SiteType),
                _lab.Token);

            Ids["site"] = IdOf(site);

            return site;
        }

        /// <summary>Creates groups whose first member has a hidden, a visible, a missing or an empty display.</summary>
        internal async Task CreateEdgeGroupsAsync()
        {
            Ids["hidden-first"] = await MakeGroupAsync(
                "hidden first",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["$ref"] = "Users/" + Ids["alpha"] },
                new
                {
                    value = Ids["beta"],
                    display = "Alpha",
                });

            Ids["bravo"] = await MakeGroupAsync(
                "visible first",
                new
                {
                    value = Ids["alpha"],
                    display = "Bravo",
                });

            Ids["missing-first"] = await MakeGroupAsync(
                "first lacks display",
                new { value = Ids["alpha"] },
                new
                {
                    value = Ids["beta"],
                    display = "Aaron",
                });

            Ids["empty-display"] = await MakeGroupAsync(
                "empty display",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["$ref"] = "Users/" + Ids["alpha"],
                    ["display"] = string.Empty,
                });
        }

        internal static string IdOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The resource of the case has no id.");

        private async Task<string> MakeGroupAsync(
            string name,
            params object[] members
        )
        {
            var groupType = ScimIdentityResourceTypes.Group;
            var json = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { groupType.BaseSchema.Id },
                    displayName = name,
                    members,
                });

            var created = await _lab.Store.CreateAsync(
                ScimSearchCaseValues.MembershipLab.Scope,
                groupType,
                ScimResourceInputValidator.Parse(json, groupType),
                _lab.Token);

            return IdOf(created);
        }
    }
}
