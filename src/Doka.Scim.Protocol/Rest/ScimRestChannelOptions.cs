namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     The REST channel of a tenant: the route prefix, the customer formats of its users and groups, how long a write
///     stays replayable under its idempotency key, and where the problem types are documented.
/// </summary>
[PublicAPI]
public sealed class ScimRestChannelOptions
{
    /// <summary>
    ///     Configures a REST channel below <c>/{prefix}/users/{key}</c> and <c>/{prefix}/groups/{key}</c>.
    /// </summary>
    /// <param name="prefix">One path segment of letters, digits, '-', '_' or '.'.</param>
    /// <param name="users">The user collection, or null when the channel serves no users.</param>
    /// <param name="groups">The group collection, or null when the channel serves no groups.</param>
    public ScimRestChannelOptions(
        string prefix,
        ScimRestResource? users,
        ScimRestResource? groups
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        if (prefix is "." or ".."
            || !prefix.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
        {
            throw new ArgumentException("A REST prefix is one path segment.", nameof(prefix));
        }

        if (users is null
            && groups is null)
        {
            throw new ArgumentException("A REST channel serves users, groups or both.", nameof(users));
        }

        if (users is not null
            && users.Type.BaseSchema.Id != ScimIdentitySchemas.User.Id)
        {
            throw new ArgumentException("The user collection needs the SCIM User base schema.", nameof(users));
        }

        if (groups is not null
            && groups.Type.BaseSchema.Id != ScimIdentitySchemas.Group.Id)
        {
            throw new ArgumentException("The group collection needs the SCIM Group base schema.", nameof(groups));
        }

        if (groups is { MemberKeysField.IsEmpty: false }
            && users is null)
        {
            throw new ArgumentException("Member keys resolve through the user collection.", nameof(users));
        }

        Prefix = prefix;
        Users = users;
        Groups = groups;
    }

    /// <summary>Gets the route prefix of the channel.</summary>
    public string Prefix { get; }

    /// <summary>Gets the user collection, or null.</summary>
    public ScimRestResource? Users { get; }

    /// <summary>Gets the group collection, or null.</summary>
    public ScimRestResource? Groups { get; }

    /// <summary>Gets how long a write stays replayable under its idempotency key.</summary>
    /// <remarks>An expired key counts as unseen; a client must not retry after this time.</remarks>
    public TimeSpan IdempotencyRetention
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            field = value;
        }
    } = TimeSpan.FromHours(24);

    /// <summary>
    ///     Gets the absolute URI that the problem code follows directly in the type of a problem, so it ends with
    /// <c>#</c>, <c>/</c> or another separator. The default is the published guide of this channel.
    /// </summary>
    /// <remarks>
    ///     The type should resolve to documentation of the problem (RFC 9457 section 4). A host that publishes the
    ///     codes of <see cref="ScimRestProblemCodes" /> itself names its own pages here.
    /// </remarks>
    public Uri ProblemTypeBase
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsAbsoluteUri)
            {
                throw new ArgumentException("The base of the problem types is an absolute URI.", nameof(value));
            }

            field = value;
        }
    } = new("https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#");
}
