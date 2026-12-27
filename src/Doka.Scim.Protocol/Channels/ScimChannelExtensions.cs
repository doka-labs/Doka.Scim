namespace Doka.Scim.Protocol.Channels;

/// <summary>Registers the configured channels of the host.</summary>
[PublicAPI]
public static class ScimChannelExtensions
{
    /// <param name="services">The service collection of the host.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Registers channels whose field paths resolve against the resource types of the catalog. The
        ///     configuration is fixed at registration.
        /// </summary>
        /// <remarks>
        ///     The host start fails with an <see cref="OptionsValidationException" /> for an unknown resource type, an
        ///     unknown field path, a write grant on a readOnly attribute, a grant per type value on an attribute
        ///     without a <c>type</c> sub-attribute, a duplicate channel id, an identical caller match of two channels,
        ///     a channel without operations, a tenant id without text and a SET feed bound to an unknown channel or to
        ///     two channels of one tenant. A registration without any channel starts, but no caller maps to a channel;
        ///     an <see cref="IScimChannelResolver" /> only selects a configured one. Once a channel is registered,
        ///     every SCIM operation runs as one channel: the caller selects it by its caller matches or through the
        ///     resolver, and a registered <see cref="IScimProvisioningAccessResolver" /> may only narrow its rights.
        /// </remarks>
        public IServiceCollection AddScimChannels(
            ScimResourceCatalog catalog,
            Action<ScimChannelsBuilder> configure
        )
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(catalog);
            ArgumentNullException.ThrowIfNull(configure);
            var builder = new ScimChannelsBuilder();
            configure(builder);
            var channels = builder.Channels.ToArray();
            var feeds = builder.Feeds.ToArray();
            var serviceBase = builder.ServiceBase;
            var capabilities = builder.Capabilities;
            if (serviceBase is not null)
            {
                ScimServiceBase.Validate(serviceBase);
            }

            services.TryAddEnumerable(
                ServiceDescriptor.Singleton<IValidateOptions<ScimChannelConfiguration>, Validator>());

            services.TryAddSingleton<ScimChannelRegistry>();

            services
                .AddOptions<ScimChannelConfiguration>()
                .Configure(configuration =>
                {
                    configuration.Entries.AddRange(channels.Select(channel => (catalog, channel)));
                    configuration.Feeds.AddRange(feeds);
                    configuration.ServiceBase = serviceBase ?? configuration.ServiceBase;
                    configuration.Capabilities = capabilities ?? configuration.Capabilities;
                })
                .ValidateOnStart();

            return services;
        }
    }

    private sealed class Validator : IValidateOptions<ScimChannelConfiguration>
    {
        public ValidateOptionsResult Validate(
            string? name,
            ScimChannelConfiguration options
        )
        {
            List<string> errors = [];
            var compiled = ScimChannelCompiler.Compile(options.Entries, errors);
            _ = ScimChannelFeedRule.Bind(compiled, options.Feeds, errors);

            return errors.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(errors);
        }
    }
}
