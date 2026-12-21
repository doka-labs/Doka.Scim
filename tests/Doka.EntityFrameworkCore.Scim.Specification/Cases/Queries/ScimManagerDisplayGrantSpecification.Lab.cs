using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagerDisplayGrantSpecification<TServer>
{
    /// <summary>
    /// Three managers and four employees: one managed by Alpha through its value, one by Zulu through its reference,
    /// one by a manager whose display is never granted, and one without a manager. Roles name them in theory data.
    /// </summary>
    private sealed class DisplayLab : IAsyncDisposable
    {
        private readonly ScimSearchContext _db;

        private readonly ScimAdapterHost _host;
        private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
        private readonly EfScimStore<ScimSearchContext> _store;

        private DisplayLab(
            ScimAdapterHost host
        )
        {
            _host = host;
            _db = host.CreateSearchContext(Observer);
            var preparation = new ScimUserNamePreparation();
            _store = new EfScimStore<ScimSearchContext>(_db, preparation, TimeProvider.System, []);
            Search = new EfScimIdentitySearch<ScimSearchContext>(_db, preparation);
        }

        internal static string ZuluDisplay => $"Zulu \u03A9 \U0001F680 e{(char)0x0301} \"\\ +";

        internal ScimQueryObserver Observer { get; } = new();

        internal EfScimIdentitySearch<ScimSearchContext> Search { get; }

        /// <summary>Gets the request sorted by the manager display name, with both granted managers.</summary>
        internal ScimIdentitySearchRequest Request => new(
            ScimManagerDisplayGrantValues.DisplayLab.Scope,
            ScimManagerDisplayGrantValues.DisplayLab.User,
            null,
            ScimManagerDisplayGrantValues.DisplayLab.Path,
            false,
            1,
            2,
            true,
            null,
            (_, _) => true,
            IdsOf("first second private missing"),
            CanReadSchema: _ => true)
        {
            ManagerDisplayTargets = Grants("alpha zulu"),
        };

        /// <summary>Gets the unsorted request for the version tags of every employee.</summary>
        internal ScimIdentitySearchRequest Versioned => Request with
        {
            SortBy = null,
            Count = 4,
            VersionVariant = new string('b', 64),
        };

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<DisplayLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var lab = new DisplayLab(await ScimAdapterHost.StartAsync(database, cancellationToken));
            await lab.CreateAsync("alpha", "lead-a", "Alpha", null, null, cancellationToken);
            await lab.CreateAsync("zulu", "lead-z", ZuluDisplay, null, null, cancellationToken);
            await lab.CreateAsync("hidden", "lead-hidden", "Aaron", null, null, cancellationToken);
            await lab.CreateAsync("first", "employee-a", null, "value", "alpha", cancellationToken);
            await lab.CreateAsync("second", "employee-z", null, "$ref", "zulu", cancellationToken);
            await lab.CreateAsync("private", "employee-hidden", null, "value", "hidden", cancellationToken);
            await lab.CreateAsync("missing", "employee-no-manager", null, null, null, cancellationToken);

            return lab;
        }

        internal static ScimFilter Parse(
            string text
        ) => ScimFilterParser.TryParse(text, out var filter, out _)
            ? filter
            : throw new InvalidOperationException("The filter of the case does not parse.");

        internal static ScimFilter Assigned() => Parse(ScimManagerDisplayGrantValues.DisplayLab.Path + " pr");

        internal static string IdOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The resource of the case has no id.");

        internal static string VersionOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("meta")
                .GetProperty("version")
                .GetString()
            ?? throw new InvalidOperationException("The resource of the case has no version.");

        internal string[] IdsOf(
            string roles
        ) => roles
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(role => _ids[role])

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal ScimManagerDisplayTargets Grants(
            string roles
        ) => new(IdsOf(roles));

        /// <summary>Orders the employees by the manager display: assigned names first, then the rest by id.</summary>
        internal Dictionary<bool, string[]> DisplayOrder()
        {
            var unassigned = IdsOf("private missing")
                .Order(StringComparer.Ordinal)
                .ToArray();

            return new Dictionary<bool, string[]>
            {
                [false] = [.. IdsOf("first second"), .. unassigned],
                [true] = [.. unassigned, .. IdsOf("second first")],
            };
        }

        /// <summary>Reads the version tag of every employee under the granted managers.</summary>
        internal async Task<Dictionary<string, string>> VersionsAsync(
            string grants,
            CancellationToken cancellationToken
        )
        {
            var page = await Search.SearchAsync(
                Versioned with { ManagerDisplayTargets = Grants(grants) },
                cancellationToken);

            return (page.Snapshots ?? throw new InvalidOperationException("The search returned no snapshots."))
                .ToDictionary(IdOf, VersionOf, StringComparer.Ordinal);
        }

        /// <summary>Orders the employees by their version tag as the store compares sort keys.</summary>
        internal static string[] VersionOrder(
            Dictionary<string, string> versions,
            bool descending
        ) => ScimManagerDisplayGrantValues
            .DisplayLab
            .VersionOrders[descending](versions, Comparer<string>.Create(ScimStringComparison.CompareKeys))
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => item.Key)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        /// <summary>Changes the nick name of one role as the writing channel of the scope.</summary>
        internal Task<ScimResourceSnapshot> PatchNickNameAsync(
            ScimProvisioningScope scope,
            string role,
            CancellationToken cancellationToken
        ) => _store.PatchAsync(
            scope,
            ScimManagerDisplayGrantValues.DisplayLab.User,
            _ids[role],
            ScimPatchParser.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"nickName","value":"Nick"}]}
                    """u8.ToArray(),
                ScimManagerDisplayGrantValues.DisplayLab.User),
            null,
            cancellationToken);

        private async Task CreateAsync(
            string role,
            string name,
            string? display,
            string? link,
            string? managerRole,
            CancellationToken cancellationToken
        )
        {
            var body = new Dictionary<string, object>
            {
                ["userName"] = name,
                ["schemas"] = new[] { ScimManagerDisplayGrantValues.DisplayLab.User.BaseSchema.Id },
            };

            if (display is not null)
            {
                body["displayName"] = display;
            }

            if (link is not null
                && managerRole is not null)
            {
                var target = _ids[managerRole];
                var linkValues = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["value"] = target,
                    ["$ref"] = new Uri(
                        ScimManagerDisplayGrantValues.DisplayLab.Root,
                        "Users/" + Uri.EscapeDataString(target)).AbsoluteUri,
                };

                body["schemas"] = new[]
                {
                    ScimManagerDisplayGrantValues.DisplayLab.User.BaseSchema.Id,
                    ScimManagerDisplayGrantValues.DisplayLab.Enterprise,
                };

                body[ScimManagerDisplayGrantValues.DisplayLab.Enterprise] = new
                {
                    manager = new Dictionary<string, string> { [link] = linkValues[link] },
                };
            }

            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(body),
                ScimManagerDisplayGrantValues.DisplayLab.User);

            _ids[role] = IdOf(
                await _store.CreateAsync(
                    ScimManagerDisplayGrantValues.DisplayLab.Scope,
                    ScimManagerDisplayGrantValues.DisplayLab.User,
                    input,
                    cancellationToken));
        }
    }
}
