namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Declares the channels of one tenant with read grants and ranks for users and groups, and starts them through
/// <c>AddScimChannels</c> as a host would, so that the store and the pipeline run against the configured policy.
/// </summary>
/// <remarks>
///     Every channel may perform every operation and write every field that is not readOnly. A channel with
///     explicit write grants may create only when they cover the name of a user or a group. WHY: With several
///     channels each of them writes every field, and the start requires a rank from every writer of a shared field.
///     A field without a declared rank therefore receives rank 0 from each channel, so that the last writer wins on
///     it as it would without a rank.
/// </remarks>
internal sealed class ScimTestChannelFields
{
    private static readonly ConditionalWeakTable<IScimChannelFields, IServiceProvider> s_services = new();

    private static readonly ScimResourceTypeDefinition[] s_types =
        [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group];

    private readonly List<(string Id, string[] Reads, string[]? Writes, (string Field, int Rank)[] Ranks)> _channels =
        [];

    private readonly HashSet<string> _rejecting = new(StringComparer.Ordinal);
    private readonly string _tenant;

    private readonly ScimResourceTypeDefinition[] _types;
    private IScimChannelFields? _fields;

    internal ScimTestChannelFields(
        string tenant = "channels",
        ScimResourceTypeDefinition[]? types = null
    )
    {
        _tenant = tenant;
        _types = types ?? s_types;
    }

    /// <summary>Gets the started channels of the tenant.</summary>
    internal IScimChannelFields Fields => _fields ??= Start();

    /// <summary>Gets the channel services of the configuration that served <paramref name="fields" />.</summary>
    internal static IServiceProvider ServicesOf(
        IScimChannelFields fields
    ) => s_services.TryGetValue(fields, out var services)
        ? services
        : throw new InvalidOperationException("The fields were not started by a test channel configuration.");

    /// <summary>
    ///     Adds a channel that reads the listed fields, or every field for <c>*</c>, with ranks per field.
    /// </summary>
    internal ScimTestChannelFields With(
        string channelId,
        string[] reads,
        params (string Field, int Rank)[] ranks
    )
    {
        _channels.Add((channelId, reads, null, ranks));
        _fields = null;

        return this;
    }

    /// <summary>
    ///     Adds a channel that reads and writes exactly the listed fields, with ranks per field; a field without a
    ///     declared rank receives rank 0 when several channels are declared.
    /// </summary>
    internal ScimTestChannelFields WithGrants(
        string channelId,
        string[] reads,
        string[] writes,
        params (string Field, int Rank)[] ranks
    )
    {
        _channels.Add((channelId, reads, writes, ranks));
        _fields = null;

        return this;
    }

    /// <summary>Lets the channel reject members that do not exist for it instead of ignoring them.</summary>
    internal ScimTestChannelFields RejectingUnknownMembers(
        string channelId
    )
    {
        _rejecting.Add(channelId);
        _fields = null;

        return this;
    }

    private IScimChannelFields Start()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddScimChannels(
                new ScimResourceCatalog(_types),
                builder =>
                {
                    foreach (var (id, reads, writes, ranks) in _channels)
                    {
                        builder.Add(Channel(id, reads, writes, ranks));
                    }
                })
            .BuildServiceProvider();

        var fields = services
            .GetRequiredService<ScimChannelRegistry>()
            .FieldsOf(_tenant);

        s_services.AddOrUpdate(fields, services);

        return fields;
    }

    private ScimChannel Channel(
        string id,
        string[] reads,
        string[]? writes,
        (string Field, int Rank)[] ranks
    ) => new(
        id,
        ScimChannelKind.Scim,
        CanCreate(writes, ranks)
            ? ScimTestChannels.All
            : ScimTestChannels.All & ~ScimChannelOperations.Create,
        [],
        _types
            .Select(type => Grant(type, reads, writes, ranks))
            .ToList())
    {
        TenantId = _tenant,
        RejectUnknownMembers = _rejecting.Contains(id),
    };

    /// <summary>Checks whether the write grants cover the required name of a user or a group.</summary>
    private static bool CanCreate(
        string[]? writes,
        (string Field, int Rank)[] ranks
    ) => writes is null
        || writes
            .Concat(ranks.Select(rank => rank.Field))
            .Any(path => path is "userName" or "displayName");

    private ScimChannelResourceGrant Grant(
        ScimResourceTypeDefinition type,
        string[] reads,
        string[]? explicitWrites,
        (string Field, int Rank)[] ranks
    )
    {
        var full = ScimTestChannels.Full(type);
        var declared = ranks
            .Where(rank => Resolves(type, rank.Field))
            .ToDictionary(rank => rank.Field, rank => rank.Rank, StringComparer.Ordinal);

        var writes = (explicitWrites?.Where(path => Resolves(type, path)) ?? full.Write)
            .Concat(declared.Keys)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var ranked = _channels.Count > 1
            ? writes.ToDictionary(path => path, declared.GetValueOrDefault, StringComparer.Ordinal)
            : declared;

        return new ScimChannelResourceGrant(
            type.Name,
            reads.Contains("*")
                ? full.Read
                : reads.Where(path => Resolves(type, path)),
            writes,
            ranked);
    }

    /// <summary>Checks whether the top-level attribute of a field path exists on the type.</summary>
    private static bool Resolves(
        ScimResourceTypeDefinition type,
        string path
    )
    {
        var local = path
            .Split('[')[0];

        var separator = local.LastIndexOf(':');
        var schema = separator < 0
            ? null
            : local[..separator];

        var attribute = local[(separator + 1)..]
            .Split('.')[0];

        return type.TryResolveAttribute(schema, attribute, null, out _);
    }
}
