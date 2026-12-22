namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimEntraLab
{
    /// <summary>The administrator of a staff source whose employees carry work emails in an extension too.</summary>
    internal static ScimProvisioningScope StaffAdmin { get; } = new("tenant", "staff", "administrator");

    private static ScimSchemaDefinition StaffContact { get; } = new(
        "urn:example:staff:contact",
        "StaffContact",
        [ScimIdentitySchemas.User.Attributes.Single(attribute => attribute.Name == "emails")]);

    internal static ScimResourceTypeDefinition Employee { get; } = new(
        "Employee",
        "/Employees",
        ScimIdentitySchemas.User,
        [new ScimSchemaExtension(StaffContact, false)]);

    /// <summary>An employee with extension work emails, and core work emails that duplicate a type or not.</summary>
    internal static ScimResourceInput EmployeeInput(
        bool duplicate
    )
    {
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(User(duplicate))
            ?? throw new InvalidOperationException("The user body is empty.");

        data["schemas"] = JsonSerializer.SerializeToElement(new[] { Employee.BaseSchema.Id, StaffContact.Id });
        data[StaffContact.Id] = JsonSerializer.SerializeToElement(
            new
            {
                emails = new[]
                {
                    new
                    {
                        type = "work",
                        value = "extra1@example.org",
                    },
                    new
                    {
                        type = "work",
                        value = "extra2@example.org",
                    },
                },
            });

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(data), Employee);
    }

    /// <summary>Creates an employee whose core work emails duplicate a type and returns its id.</summary>
    internal async Task<string> ArrangeEmployeeAsync()
    {
        var employee = await WithResourcesAsync(resources => resources.CreateAsync(
            StaffAdmin,
            Employee,
            EmployeeInput(true),
            _cancellationToken));

        return employee
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The employee has no id.");
    }

    /// <summary>
    /// Creates two groups whose display names are equal under Entra matching and a user with two work emails.
    /// </summary>
    internal async Task ArrangeSeedAsync()
    {
        await ArrangeAsync("one", HttpMethod.Post, "Groups", Group("Stra\u00dfe"), HttpStatusCode.Created);
        await ArrangeAsync("two", HttpMethod.Post, "Groups", Group("STRASSE"), HttpStatusCode.Created);
        await ArrangeAsync("user", HttpMethod.Post, "Users", User(true), HttpStatusCode.Created);
    }

    /// <summary>Repairs both conflicts of the seed.</summary>
    internal async Task ArrangeRepairedAsync()
    {
        await ArrangeSeedAsync();
        await ArrangeAsync(
            "repair-group",
            HttpMethod.Put,
            "Groups/" + IdOf("two"),
            Group("repaired"),
            HttpStatusCode.OK);

        await ArrangeAsync("repair-user", HttpMethod.Put, "Users/" + IdOf("user"), User(false), HttpStatusCode.OK);
    }

    /// <summary>Activates the Entra binding against a racing write at revision 0, then a second binding.</summary>
    internal async Task ArrangeActivatedAsync()
    {
        await ArrangeRepairedAsync();
        var race = await RaceActivationAsync(0);
        if (race != (true, true, HttpStatusCode.Conflict))
        {
            throw new InvalidOperationException($"The first activation did not win its race: {race}.");
        }

        await ArrangeChangeAsync("another", 1, true);
    }

    /// <summary>Deactivates the Entra binding while the second binding stays active.</summary>
    internal async Task ArrangeEntraDeactivatedAsync()
    {
        await ArrangeActivatedAsync();
        await ArrangeChangeAsync("entra", 2, false);
    }

    /// <summary>Deactivates both bindings.</summary>
    internal async Task ArrangeAllDeactivatedAsync()
    {
        await ArrangeEntraDeactivatedAsync();
        await ArrangeChangeAsync("another", 3, false);
    }

    /// <summary>Creates a duplicate group name while no binding is active.</summary>
    internal async Task ArrangeDuplicateAsync()
    {
        await ArrangeAllDeactivatedAsync();
        await ArrangeAsync("final", HttpMethod.Post, "Groups", Group("STRASSE"), HttpStatusCode.Created);
    }

    /// <summary>
    /// Deletes the duplicate, activates and deactivates the Entra binding, and activates it again against a racing
    /// write, so the binding ends active at revision 7.
    /// </summary>
    internal async Task ArrangeReactivatedAsync()
    {
        await ArrangeDuplicateAsync();
        await ArrangeAsync("deleted", HttpMethod.Delete, "Groups/" + IdOf("final"), null, HttpStatusCode.NoContent);
        await ArrangeChangeAsync("entra", 4, true);
        await ArrangeChangeAsync("entra", 5, false);
        var race = await RaceActivationAsync(6);
        if (race != (true, true, HttpStatusCode.Conflict))
        {
            throw new InvalidOperationException($"The reactivation did not win its race: {race}.");
        }
    }

    /// <summary>Creates a group whose members are the user and the first group, under the active binding.</summary>
    internal async Task ArrangeNestedAsync()
    {
        await ArrangeActivatedAsync();
        var nested = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.Group.Id },
                displayName = "nested",
                members = new[] { new { value = IdOf("user") }, new { value = IdOf("one") } },
            });

        await ArrangeAsync("nested", HttpMethod.Post, "Groups", nested, HttpStatusCode.Created);
    }

    /// <summary>An Entra-style removal that names the member in a value filter with a null reference.</summary>
    internal string EntraRemoval() => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"Remove","path":"members","value":[{"$ref":null,"value":"""
        + JsonSerializer.Serialize(IdOf("user"))
        + "}]}]}";

    internal string AddSecondGroup()
        => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"Add","path":"members","value":[{"value":"""
            + JsonSerializer.Serialize(IdOf("two"))
            + "}]}]}";

    /// <summary>
    /// Holds a save of the Entra binding state after the inventory check, until the case releases it.
    /// </summary>
    internal sealed class ActivationGate : SaveChangesInterceptor
    {
        private volatile bool _armed;

        internal TaskCompletionSource CheckedInventory { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource RequestReceived { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Release { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Arm()
        {
            CheckedInventory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _armed = true;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            // WHY: The first activation commits its coordination row at revision 0 in a separate transaction before
            // the inventory check; only the binding change itself, at revision 1 or later, follows that check.
            var savesBinding = eventData
                .Context
                ?.ChangeTracker
                .Entries<ScimEntraBindingState>()
                .Any(item => item.State is EntityState.Added or EntityState.Modified && item.Entity.Revision > 0);

            if (_armed && savesBinding == true)
            {
                _armed = false;
                CheckedInventory.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>Records executed commands while recording is on, and runs a hook after each command.</summary>
    internal sealed class CommandLog
    {
        private List<string>? _commands;

        /// <summary>Runs after every executed command while set.</summary>
        internal Action? AfterCommand { get; set; }

        internal IReadOnlyList<string> Commands => _commands ?? [];

        internal void StartRecording() => _commands = [];

        internal void Record(
            string commandText
        )
        {
            _commands?.Add(commandText);
            AfterCommand?.Invoke();
        }
    }

    internal sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }

        public DbSet<Effect> Effects => Set<Effect>();
    }

    internal sealed class Effect
    {
        public long Id { get; init; }

        public string ResourceId { get; init; } = "";
    }

    /// <summary>Maps every write to one effect row of the written resource.</summary>
    private sealed class Mapping : IScimResourceMapping<Host>
    {
        public Task StageAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            var resource = after ?? before ?? throw new InvalidOperationException("The write has no resource.");
            context.Add(
                new Effect
                {
                    ResourceId = resource
                            .Resource
                            .GetProperty("id")
                            .GetString()
                        ?? throw new InvalidOperationException("The resource has no id."),
                });

            return Task.CompletedTask;
        }
    }

    /// <summary>Lets the administrator manage and inspect profiles while management is allowed.</summary>
    internal sealed class Authority : IScimEntraProfileAuthority
    {
        internal bool AllowsManagement { get; set; } = true;

        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => AllowsManagement && administrator.ActorId == "administrator";

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => administrator.ActorId == "administrator";

        public string DescribeWriteConflict(
            ScimEntraConflict rule
        ) => rule == ScimEntraConflict.GroupDisplayName
            ? "Group display name conflict."
            : "Email type conflict.";
    }

    /// <summary>
    /// Resolves each caller to the identity provider source, a foreign caller to another source, and the Entra
    /// callers to the Entra channel; a split caller binds groups and users to different connections, and a rebound
    /// caller alternates its connection on every resolution.
    /// </summary>
    private sealed class Access : IScimProvisioningAccessResolver
    {
        private static readonly HashSet<string> s_entraCallers = new(
            ["entra", "split", "rebound", "rebound-read"],
            StringComparer.Ordinal);

        private int _reboundResolutions;

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var actor = caller.Identity?.Name ?? throw new InvalidOperationException("The caller has no name.");
            var source = actor == "foreign"
                ? "other"
                : "idp";

            var scope = new ScimProvisioningScope("tenant", source, actor);
            if (actor == "split")
            {
                scope = scope.WithEntraConnection(
                    resourceType.Name == "Group"
                        ? "another"
                        : "entra");
            }

            if (actor is "rebound" or "rebound-read")
            {
                scope = scope.WithEntraConnection(
                    Interlocked.Increment(ref _reboundResolutions) % 2 == 1
                        ? "entra"
                        : "another");
            }

            return ValueTask.FromResult<ScimProvisioningAccess?>(
                new ScimProvisioningAccess(
                    scope,
                    new Uri("https://scim.example/scim/"),
                    _ => true,
                    (_, _) => true,
                    (_, _) => true,
                    new ScimSearchGrant(null, "test-policy")));
        }

        /// <summary>
        ///     Gets the profile of the channel each caller runs as: the Entra callers use the Entra channel.
        /// </summary>
        internal static ScimCompatibilityProfile ProfileOf(
            ClaimsPrincipal caller
        ) => s_entraCallers.Contains(caller.Identity?.Name ?? string.Empty)
            ? ScimCompatibilityProfile.Entra
            : ScimCompatibilityProfile.Default;
    }
}
