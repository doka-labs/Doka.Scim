using System.Collections.Immutable;
using System.Data;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A user in the group Alpha, searched together with the group while a concurrent write renames the group to Zulu
/// right after the search counted its matches.
/// </summary>
internal sealed class ScimLivePageLab : IAsyncDisposable
{
    private static readonly ScimResourceTypeDefinition s_groupType = ScimIdentityResourceTypes.Group;

    private static readonly Dictionary<bool, string> s_sources = new()
    {
        [true] = "host",
        [false] = "provider",
    };

    private readonly ScimWriteCommand _attempted = new();

    private readonly ScimAdapterHost _host;
    private readonly ScimSearchContext _reader;

    private readonly ImmutableArray<ScimPatchOperation> _rename = ScimPatchParser.Parse(
        ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":"""u8
            + """[{"op":"replace","path":"displayName","value":"Zulu"}]}"""u8).ToArray(),
        s_groupType);

    private readonly ScimProvisioningScope _scope;
    private readonly CancellationTokenSource _timeout;
    private readonly ScimSearchContext _writer;

    private ScimLivePageLab(
        ScimAdapterHost host,
        bool hostOwnsSnapshot,
        CancellationToken cancellationToken
    )
    {
        _host = host;
        _scope = new ScimProvisioningScope("live-page", s_sources[hostOwnsSnapshot], "client");

        _timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _writer = new ScimSearchContext(
            host
                .CreateOptions<ScimSearchContext>()
                .AddInterceptors(_attempted, TransactionStart)
                .Options);

        Store = new EfScimStore<ScimSearchContext>(_writer, new ScimUserNamePreparation(), TimeProvider.System, []);
        var signals = new Dictionary<string, Task>(StringComparer.Ordinal)
        {
            ["Microsoft.EntityFrameworkCore.Sqlite"] = TransactionStart.Started.Task,
        };

        Observer = new ScimWriteAfterCount(
            WriteAsync,
            hostOwnsSnapshot,
            signals.GetValueOrDefault(host.ProviderName, _attempted.Started.Task));

        _reader = new ScimSearchContext(
            host
                .CreateOptions<ScimSearchContext>()
                .AddInterceptors(Observer)
                .Options);

        Service = new EfScimIdentitySearch<ScimSearchContext>(_reader, new ScimUserNamePreparation());
    }

    internal ScimWriteTransactionStart TransactionStart { get; } = new();

    internal ScimWriteAfterCount Observer { get; }

    private EfScimStore<ScimSearchContext> Store { get; }

    private EfScimIdentitySearch<ScimSearchContext> Service { get; }

    internal string UserId { get; private set; } = string.Empty;

    internal string GroupId { get; private set; } = string.Empty;

    private CancellationToken Token => _timeout.Token;

    internal DatabaseFacade Reader => _reader.Database;

    private ScimIdentitySearchRequest Users => new(
        _scope,
        ScimIdentityResourceTypes.User,
        ScimFilterParser.TryParse("meta.resourceType eq \"User\" or displayName eq \"Alpha\"", out var filter, out _)
            ? filter
            : throw new InvalidOperationException("The filter of the case does not parse."),
        "displayName",
        false,
        1,
        10,
        true,
        null,
        (_, _) => true,
        null);

    private ScimIdentitySearchRequest[] Requests
    {
        get
        {
            // WHY: A root search compares the parsed filter by reference, so both types share one instance.
            var users = Users;

            return [users, users with { ResourceType = s_groupType }];
        }
    }

    public async ValueTask DisposeAsync()
    {
        // WHY: The rename that the search started runs on the writer context. It has to end before that context is
        // disposed, whether or not the case waited for it; its outcome belongs to the case that asserts it.
        if (Observer.Write is { } write)
        {
            await _timeout.CancelAsync();
            await write.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await _reader.DisposeAsync();
        await _writer.DisposeAsync();
        _timeout.Dispose();
        await _host.DisposeAsync();
    }

    internal static async Task<ScimLivePageLab> StartAsync(
        ScimTestDatabase database,
        bool hostOwnsSnapshot,
        CancellationToken cancellationToken
    )
    {
        var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = new ScimLivePageLab(host, hostOwnsSnapshot, cancellationToken);
        await lab.CreateMembershipAsync();

        return lab;
    }

    /// <summary>Searches users and groups while the rename runs; returns the page.</summary>
    internal Task<ScimIdentityPage> SearchAsync() => Service.SearchAsync(Requests, Token);

    /// <summary>Searches inside a repeatable-read transaction the host owns and commits it afterwards.</summary>
    internal async Task<ScimIdentityPage> SearchInHostSnapshotAsync()
    {
        await using var snapshot = await _reader.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, Token);
        var page = await Service.SearchAsync(Requests, Token);
        await snapshot.CommitAsync(Token);

        return page;
    }

    /// <summary>Waits for the concurrent rename that the first search started.</summary>
    internal Task WaitForWriteAsync() => (Observer.Write
        ?? throw new InvalidOperationException("The search started no write.")).WaitAsync(Token);

    private async Task WriteAsync(
        CancellationToken cancellationToken
    )
    {
        _attempted.Armed = true;
        TransactionStart.Armed = true;
        await Store.PatchAsync(_scope, s_groupType, GroupId, _rename, null, cancellationToken);
    }

    private async Task CreateMembershipAsync()
    {
        var user = await Store.CreateUserAsync(_scope, new ScimUserCreate("member", null, "Member", true), Token);
        UserId = user.Id;
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { s_groupType.BaseSchema.Id },
                    displayName = "Alpha",
                    members = new[]
                    {
                        new
                        {
                            value = user.Id,
                            type = "User",
                        },
                    },
                }),
            s_groupType);

        var group = await Store.CreateAsync(_scope, s_groupType, input, Token);
        GroupId = group
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The group of the case has no id.");
    }
}
