namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Carries the caller, the services and the method of one SCIM operation, together with the results that the
///     steps of the operation pass to each other, without depending on a transport.
/// </summary>
/// <remarks>
///     The item store is not thread-safe: one operation uses its context from one logical flow at a time.
/// </remarks>
[PublicAPI]
public sealed class ScimOperationContext
{
    private readonly Dictionary<Type, object> _items = [];

    /// <summary>Creates the context of one operation.</summary>
    /// <param name="caller">The authenticated or anonymous caller of the operation.</param>
    /// <param name="services">The services of the operation's scope.</param>
    /// <param name="method">The upper-case method name, as in <see cref="ScimHttpMethods" />.</param>
    public ScimOperationContext(
        ClaimsPrincipal caller,
        IServiceProvider services,
        string method
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(method);
        Caller = caller;
        Services = services;
        Method = method;
    }

    /// <summary>Gets the caller of the operation.</summary>
    public ClaimsPrincipal Caller { get; }

    /// <summary>Gets the services of the operation's scope.</summary>
    public IServiceProvider Services { get; }

    /// <summary>Gets the upper-case method name, as in <see cref="ScimHttpMethods" />.</summary>
    public string Method { get; }

    /// <summary>
    ///     Gets the configured channel the operation runs as, or null to map the caller to its channel. A file job
    ///     without a caller names its channel here.
    /// </summary>
    public string? ChannelId { get; init; }

    /// <summary>Gets the resource catalog of the endpoint that serves the operation, or null.</summary>
    public ScimResourceCatalog? Catalog { get; init; }

    /// <summary>Gets or sets the kind of input the operation comes from, which its channel must serve.</summary>
    internal ScimChannelKind Input { get; set; } = ScimChannelKind.Scim;

    /// <summary>
    ///     Gets whether a job admitted the operation as part of a whole run, so that its searches draw on no search
    ///     budget of a client.
    /// </summary>
    internal bool RunAdmitted { get; init; }

    /// <summary>
    ///     Gets or sets whether a schema, or a field of a schema, belongs to the key attribute that a channel search
    ///     may filter on although the channel cannot read it; null when the search resolves no key.
    /// </summary>
    internal Func<string, string?, bool>? ResolvableKey { get; set; }

    /// <summary>
    ///     Gets or sets whether the provider wrote the search query itself, so that the search features and pagination
    ///     methods offered to clients do not limit it.
    /// </summary>
    internal bool OwnQuery { get; set; }

    /// <summary>Gets the result that a step stored under <typeparamref name="T" />, or null.</summary>
    /// <typeparam name="T">The type under which the result is stored.</typeparam>
    public T? Get<T>()
        where T : class => _items.TryGetValue(typeof(T), out var item)
        ? (T)item
        : null;

    /// <summary>Stores a result of type <typeparamref name="T" />, or removes it when the value is null.</summary>
    /// <typeparam name="T">The type under which the result is stored.</typeparam>
    /// <param name="value">The result, or null to remove it.</param>
    public void Set<T>(
        T? value
    )
        where T : class
    {
        if (value is null)
        {
            _items.Remove(typeof(T));
        }
        else
        {
            _items[typeof(T)] = value;
        }
    }
}
