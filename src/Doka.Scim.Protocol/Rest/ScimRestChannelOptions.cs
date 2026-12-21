namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     The REST channel of a tenant: the route prefix, the customer formats of its users and groups, and how long a
///     POST answer stays replayable under its idempotency key.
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

    /// <summary>Gets how long the answer to a POST stays replayable under its idempotency key.</summary>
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
}
