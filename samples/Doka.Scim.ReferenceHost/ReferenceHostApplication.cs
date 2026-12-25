namespace Doka.Scim.ReferenceHost;

public static class ReferenceHostApplication
{
    public static WebApplication Build(
        WebApplicationBuilder builder
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.WebHost.UseScimKestrelHosting();
        var configuration = builder.Configuration;
        var authority = RequireHttpsAddress(configuration, "Authentication:Authority");
        var audience = configuration["Authentication:Audience"];
        if (string.IsNullOrWhiteSpace(audience))
        {
            throw new InvalidOperationException("Set Authentication:Audience.");
        }

        builder
            .Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authority.AbsoluteUri.TrimEnd('/');
                options.Audience = audience;
                options.RequireHttpsMetadata = true;
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
            });

        builder.Services.AddDbContext<ReferenceContext>(options => ReferenceContext.Configure(options, configuration));
        builder.Services.AddScimResourceStore<ReferenceContext>();
        builder.Services.AddScimProvider();
        if (ReferenceSearchRate.Options(configuration) is { } searchRate)
        {
            builder.Services.AddScimSearchRate(searchRate);
        }

        var access = new ReferenceAccess(configuration);
        builder.Services.AddSingleton(access);
        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(access);
        builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(access);
        access.AddChannels(builder.Services);
        builder.Services.AddSingleton<IScimEntraProfileAuthority, ReferenceEntraConflicts>();
        access.AddSecurityEvents(builder.Services);
        if (configuration["Scim:DataProtection:KeyDirectory"] is { Length: > 0 } keys)
        {
            builder
                .Services
                .AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(keys));
        }

        builder.Services.AddHostedService<ReferenceSearchValidation>();
        var app = builder.Build();
        app.UseScimTransportSecurity();
        app.UseAuthentication();

        // WHY: The provider is mounted below /scim so that its own version handling sees the version segment: /scim/v2
        // is served, and another version such as /scim/v99 receives a SCIM error instead of an empty host 404.
        app
            .MapGroup("/scim")
            .MapScimProvider(resourceTypes: access.Catalog);

        if (ReferenceRest.Options(configuration) is { } rest)
        {
            app
                .MapGroup("/scim/v2")
                .MapScimRest(rest);
        }

        return app;
    }

    internal static Uri RequireHttpsAddress(
        IConfiguration configuration,
        string key
    )
    {
        if (!Uri.TryCreate(configuration[key], UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsWellFormedOriginalString()
            || uri.GetComponents(UriComponents.UserInfo | UriComponents.KeepDelimiter, UriFormat.UriEscaped)
                .Length
            != 0
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException(
                key + " requires an absolute HTTPS address without user information, query or fragment.");
        }

        return uri;
    }
}
