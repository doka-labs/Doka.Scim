namespace Doka.Scim.ReferenceHost;

/// <summary>
///     The optional asynchronous requests and security event feeds of the reference host, read from
/// <c>Scim:SecurityEvents</c>. Without the section the host answers every write synchronously and publishes no
///     events.
/// </summary>
internal sealed class ReferenceSecurityEvents
{
    private ReferenceSecurityEvents(
        ECDsaSecurityKey signingKey,
        ScimAsyncMode? asyncMode,
        IReadOnlyList<ReferenceFeed> feeds
    )
    {
        SigningKey = signingKey;
        AsyncMode = asyncMode;
        Feeds = feeds;
    }

    /// <summary>Gets the key that signs completion SETs and feed SETs.</summary>
    internal ECDsaSecurityKey SigningKey { get; }

    /// <summary>Gets the host default for asynchronous requests, or null when the host runs every write itself.</summary>
    internal ScimAsyncMode? AsyncMode { get; }

    internal IReadOnlyList<ReferenceFeed> Feeds { get; }

    /// <summary>
    ///     Gets the event types the feeds deliver: they publish each change as a notice of its changed attributes,
    ///     and a deletion as such.
    /// </summary>
    internal IReadOnlyList<string> EventUris => Feeds.Count == 0
        ? []
        : [ScimEventUris.CreateNotice, ScimEventUris.PutNotice, ScimEventUris.PatchNotice, ScimEventUris.Delete];

    /// <summary>
    ///     Reads the section, or returns null when it configures neither asynchronous requests nor a feed. An active
    ///     section requires a signing key and a durable data protection key directory.
    /// </summary>
    internal static ReferenceSecurityEvents? Read(
        IConfiguration configuration
    )
    {
        var section = configuration.GetSection("Scim:SecurityEvents");
        var asyncMode = section["AsyncRequest"] switch
        {
            null => (ScimAsyncMode?)null,
            "request" => ScimAsyncMode.Request,
            "long" => ScimAsyncMode.LongRunning,
            _ => throw new InvalidOperationException("Scim:SecurityEvents:AsyncRequest expects request or long."),
        };

        var feeds = section
            .GetSection("Feeds")
            .GetChildren()
            .Select(ReferenceFeed.Read)
            .ToArray();

        if (asyncMode is null
            && feeds.Length == 0)
        {
            return null;
        }

        if (feeds
                .Select(feed => feed.Id)
                .Distinct(StringComparer.Ordinal)
                .Count()
            != feeds.Length)
        {
            throw new InvalidOperationException("Each feed in Scim:SecurityEvents:Feeds needs its own Id.");
        }

        // WHY: Accepted requests and stored SETs are sealed with the data protection key ring; a ring that dies with
        // the process would leave them unreadable after a restart.
        if (string.IsNullOrWhiteSpace(configuration["Scim:DataProtection:KeyDirectory"]))
        {
            throw new InvalidOperationException(
                "Scim:SecurityEvents requires Scim:DataProtection:KeyDirectory on a durable volume.");
        }

        return new ReferenceSecurityEvents(ReadSigningKey(section), asyncMode, feeds);
    }

    private static ECDsaSecurityKey ReadSigningKey(
        IConfiguration section
    )
    {
        var path = section["SigningKey"];
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException(
                "Scim:SecurityEvents requires SigningKey, the path of a PEM P-256 private key.");
        }

        // WHY: The key signs for the lifetime of the host, so the singleton keeps it open until the process ends.
        var signer = ECDsa.Create();
        signer.ImportFromPem(File.ReadAllText(path));
        if (signer.KeySize != 256)
        {
            signer.Dispose();
            throw new InvalidOperationException("Scim:SecurityEvents:SigningKey must be a P-256 key for ES256.");
        }

        var key = new ECDsaSecurityKey(signer);
        key.KeyId = Base64UrlEncoder.Encode(key.ComputeJwkThumbprint());

        return key;
    }

    /// <summary>One push feed bound to the channel of a configured client.</summary>
    internal sealed record ReferenceFeed(
        string Id,
        string Client,
        Uri Endpoint,
        string Audience,
        string Token
    )
    {
        internal static ReferenceFeed Read(
            IConfigurationSection section
        ) => new(
            Required(section, "Id"),
            Required(section, "Client"),
            ReferenceHostApplication.RequireHttpsAddress(section, "Endpoint"),
            Required(section, "Audience"),
            Required(section, "Token"));

        private static string Required(
            IConfigurationSection section,
            string name
        ) => section[name] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException(section.Path + " requires " + name + ".");

        /// <inheritdoc />
        public override string ToString() => nameof(ReferenceFeed);
    }
}
