using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Conditions;
using Doka.AspNetCore.Scim.Delivery;
using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Bulk;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimHostOptionTests
{
    private const string Positive = "a positive number";
    private const string Timer = "more than zero and at most 4294967294 milliseconds";
    private static readonly TimeSpan s_longestTimer = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
    private static readonly TimeSpan s_tooLong = TimeSpan.FromMilliseconds(uint.MaxValue);

    /// <summary>One option value outside its range, by the option it sets.</summary>
    private static readonly Dictionary<string, InvalidOption> s_invalid = new InvalidOption[]
    {
        new(
            typeof(ScimRequestTargetOptions),
            nameof(ScimRequestTargetOptions.MaximumBytes),
            0,
            Positive,
            services => services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = 0 })),
        new(
            typeof(ScimRequestTargetOptions),
            nameof(ScimRequestTargetOptions.MaximumBytes),
            -1,
            Positive,
            services => services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = -1 })),
        new(
            typeof(ScimOperationBudgetOptions),
            nameof(ScimOperationBudgetOptions.Read),
            TimeSpan.Zero,
            Timer,
            services => services.AddSingleton(new ScimOperationBudgetOptions { Read = TimeSpan.Zero })),
        new(
            typeof(ScimOperationBudgetOptions),
            nameof(ScimOperationBudgetOptions.Read),
            s_tooLong,
            Timer,
            services => services.AddSingleton(new ScimOperationBudgetOptions { Read = s_tooLong })),
        new(
            typeof(ScimOperationBudgetOptions),
            nameof(ScimOperationBudgetOptions.Write),
            TimeSpan.Zero,
            Timer,
            services => services.AddSingleton(new ScimOperationBudgetOptions { Write = TimeSpan.Zero })),
        new(
            typeof(ScimOperationBudgetOptions),
            nameof(ScimOperationBudgetOptions.Write),
            s_tooLong,
            Timer,
            services => services.AddSingleton(new ScimOperationBudgetOptions { Write = s_tooLong })),
        new(
            typeof(ScimRequestBodyOptions),
            nameof(ScimRequestBodyOptions.MaximumReceptionTime),
            TimeSpan.Zero,
            Timer,
            services => services.AddSingleton(new ScimRequestBodyOptions { MaximumReceptionTime = TimeSpan.Zero })),
        new(
            typeof(ScimRequestBodyOptions),
            nameof(ScimRequestBodyOptions.MaximumReceptionTime),
            s_tooLong,
            Timer,
            services => services.AddSingleton(new ScimRequestBodyOptions { MaximumReceptionTime = s_tooLong })),
        new(
            typeof(ScimBulkOptions),
            nameof(ScimBulkOptions.MaxOperations),
            0,
            Positive,
            services => services.AddSingleton(new ScimBulkOptions { MaxOperations = 0 })),
        new(
            typeof(ScimBulkOptions),
            nameof(ScimBulkOptions.MaxPayloadBytes),
            0,
            Positive,
            services => services.AddSingleton(new ScimBulkOptions { MaxPayloadBytes = 0 })),
        new(
            typeof(ScimAdmissionOptions),
            nameof(ScimAdmissionOptions.Capacity),
            0,
            Positive,
            services => services.AddSingleton(new ScimAdmissionOptions { Capacity = 0 })),
        new(
            typeof(ScimAdmissionOptions),
            nameof(ScimAdmissionOptions.QueueCapacity),
            0,
            "a positive number or no value",
            services => services.AddSingleton(new ScimAdmissionOptions { QueueCapacity = 0 })),
        new(
            typeof(ScimAdmissionOptions),
            nameof(ScimAdmissionOptions.MaximumWait),
            TimeSpan.Zero,
            Timer,
            services => services.AddSingleton(new ScimAdmissionOptions { MaximumWait = TimeSpan.Zero })),
        new(
            typeof(ScimAdmissionOptions),
            nameof(ScimAdmissionOptions.MaximumWait),
            s_tooLong,
            Timer,
            services => services.AddSingleton(new ScimAdmissionOptions { MaximumWait = s_tooLong })),
    }.ToDictionary(option => option.Key, StringComparer.Ordinal);

    /// <summary>
    ///     How each host option type the provider assemblies export is validated: when the endpoints are mapped, or
    ///     by the registration method that takes the instance.
    /// </summary>
    private static readonly Dictionary<Type, bool> s_validatedWhenMapping = new()
    {
        [typeof(ScimRequestTargetOptions)] = true,
        [typeof(ScimOperationBudgetOptions)] = true,
        [typeof(ScimAdmissionOptions)] = true,
        [typeof(ScimRequestBodyOptions)] = true,
        [typeof(ScimBulkOptions)] = true,
        [typeof(ScimSearchRateOptions)] = true,
        [typeof(ScimAsyncOptions)] = false,
        [typeof(ScimSetTransportOptions)] = false,
        [typeof(ScimDeliveryWorkerOptions)] = false,
        [typeof(ScimRestChannelOptions)] = false,

        // WHY: The help page options hold a single switch, which has no value outside its range.
        [typeof(ScimHelpOptions)] = false,

        // WHY: The PUT validator option rejects an undefined rule on assignment, so no registered value is invalid.
        [typeof(ScimPutValidatorOptions)] = false,
    };

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> EntryPoints => new(ScimEntryPoints.All.Keys);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> InvalidOptions => new(s_invalid.Keys);

    public static TheoryData<string, string> InvalidOptionsPerEntryPoint()
    {
        var rows = new TheoryData<string, string>();
        foreach (var entryPoint in ScimEntryPoints.All.Keys)
        {
            foreach (var option in s_invalid.Keys)
            {
                rows.Add(entryPoint, option);
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(InvalidOptionsPerEntryPoint))]
    public async Task Map_RegisteredOptionOutsideItsRange_ThrowsDiagnosticNamingOptionValueAndRange(
        string entryPoint,
        string option
    )
    {
        // Arrange
        var invalid = s_invalid[option];
        await using var app = ScimEntryPoints.BuildHost(builder => invalid.Register(builder.Services));
        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        AssertOutsideRange(error, entryPoint, invalid);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Map_RegisteredSearchRatePolicyInvalid_ThrowsDiagnosticNamingThePolicy(
        string entryPoint
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder
            => builder.Services.AddSingleton(new ScimSearchRateOptions { QueueCapacity = 0 }));

        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        var diagnostic = AssertDiagnostic(error);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal(
            $"{entryPoint} found an invalid ScimSearchRateOptions registration: Invalid temporal search rate policy.",
            diagnostic.Reason);

        Assert.Contains("AddScimSearchRate", diagnostic.Remedy, StringComparison.Ordinal);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Map_RegisteredOptionsAtTheEndsOfTheirRanges_AddsEndpoints(
        string entryPoint
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder =>
        {
            builder.Services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = 1 });
            builder.Services.AddSingleton(
                new ScimOperationBudgetOptions
                {
                    Read = TimeSpan.FromTicks(1),
                    Write = s_longestTimer,
                });

            builder.Services.AddSingleton(new ScimRequestBodyOptions { MaximumReceptionTime = s_longestTimer });
            builder.Services.AddSingleton(
                new ScimBulkOptions
                {
                    MaxOperations = 1,
                    MaxPayloadBytes = 1,
                });

            builder.Services.AddSingleton(
                new ScimAdmissionOptions
                {
                    Capacity = 1,
                    QueueCapacity = 1,
                    MaximumWait = s_longestTimer,
                });

            builder.Services.AddSingleton(new ScimSearchRateOptions());
        });

        var routes = app.MapGroup("/scim");

        // Act
        ScimEntryPoints
            .All[entryPoint](routes);

        // Assert
        Assert.NotEmpty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Map_HostCoordinatesAdmissionItself_DoesNotCheckTheUnusedAdmissionOptions(
        string entryPoint
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder =>
        {
            builder.Services.AddSingleton(new ScimAdmissionOptions { Capacity = 0 });
            builder.Services.AddScoped<IScimAdmissionCoordinator>(_
                => throw new InvalidOperationException("Unexpected root service resolution."));
        });

        var routes = app.MapGroup("/scim");

        // Act
        ScimEntryPoints
            .All[entryPoint](routes);

        // Assert
        Assert.NotEmpty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Fact]
    public async Task Map_OptionRegisteredAsScopedOnHostThatValidatesScopes_ThrowsTheOptionDiagnostic()
    {
        // Arrange
        var invalid = s_invalid[KeyOf(typeof(ScimBulkOptions), nameof(ScimBulkOptions.MaxOperations), 0)];
        await using var app = ScimEntryPoints.BuildHost(builder =>
        {
            builder.Host.UseDefaultServiceProvider(options => options.ValidateScopes = true);
            builder.Services.AddScoped(_ => new ScimBulkOptions { MaxOperations = 0 });
        });

        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(routes.MapScimBulk);

        // Assert
        AssertOutsideRange(error, nameof(ScimBulkEndpoints.MapScimBulk), invalid);
    }

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public async Task MapScimProvider_StartedHostRegisteredOptionOutsideItsRange_ThrowsBeforeAcceptingRequests(
        string option
    )
    {
        // Arrange
        var invalid = s_invalid[option];
        var policy = new ScimProviderTestPolicy { ConfigureServices = invalid.Register };

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var host = await ScimProviderTestHost.StartAsync(policy, TestContext.Current.CancellationToken);
        });

        // Assert
        AssertOutsideRange(error, nameof(ScimProviderExtensions.MapScimProvider), invalid);
    }

    [Fact]
    public async Task
        WithScimRequestTargetLimit_RegisteredLimitOutsideItsRange_ThrowsDiagnosticNamingOptionValueAndRange()
    {
        // Arrange
        var invalid = s_invalid[KeyOf(
            typeof(ScimRequestTargetOptions),
            nameof(ScimRequestTargetOptions.MaximumBytes),
            0)];

        await using var app = ScimEntryPoints.BuildHost(builder => invalid.Register(builder.Services));
        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(routes.WithScimRequestTargetLimit);

        // Assert
        AssertOutsideRange(error, nameof(ScimHostingLimits.WithScimRequestTargetLimit), invalid);
    }

    [Fact]
    public async Task WithScimRequestTargetLimit_RegisteredLimitInsideItsRange_ReturnsTheGroup()
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder
            => builder.Services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = 1 }));

        var routes = app.MapGroup("/scim");

        // Act
        var limited = routes.WithScimRequestTargetLimit();

        // Assert
        Assert.Same(routes, limited);
    }

    [Fact]
    public void OptionTypes_ExportedByTheProviderAssemblies_AreAllClassifiedAndTheMappedOnesHaveAnInvalidCase()
    {
        // Arrange
        var classified = s_validatedWhenMapping
            .Keys
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal);

        var withInvalidCase = s_invalid
            .Values
            .Select(option => option.Type)
            .Append(typeof(ScimSearchRateOptions))
            .ToHashSet();

        // Act
        // WHY: ScimSearchOptions configures one search grant; no host registers it as an option.
        var exported = new[] { typeof(ScimProviderExtensions).Assembly, typeof(ScimOperationContext).Assembly }
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.Name.EndsWith("Options", StringComparison.Ordinal) && type != typeof(ScimSearchOptions))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal);

        // Assert
        Assert.Equal(exported, classified);
        Assert.All(
            s_validatedWhenMapping.Where(entry => entry.Value),
            entry => Assert.Contains(entry.Key, withInvalidCase));
    }

    private static string KeyOf(
        Type type,
        string property,
        object value
    ) => $"{type.Name}.{property} = {Text(value)}";

    private static string Text(
        object value
    ) => value is TimeSpan duration
        ? duration.ToString("c", CultureInfo.InvariantCulture)
        : Assert.IsType<string>(Convert.ToString(value, CultureInfo.InvariantCulture), exactMatch: false);

    private static ScimFeatureDiagnostic AssertDiagnostic(
        Exception? error
    ) => Assert.IsType<ScimFeatureDiagnostic>(
        Assert
            .IsType<InvalidOperationException>(error)
            .Data[typeof(ScimFeatureDiagnostic)]);

    private static void AssertOutsideRange(
        Exception? error,
        string entryPoint,
        InvalidOption invalid
    )
    {
        var diagnostic = AssertDiagnostic(error);
        Assert.Equal("provider", diagnostic.Feature);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal($"{entryPoint} found {invalid.Key}, outside the allowed range.", diagnostic.Reason);
        Assert.Equal($"Set {invalid.Type.Name}.{invalid.Property} to {invalid.Range}.", diagnostic.Remedy);
    }

    private sealed record InvalidOption(
        Type Type,
        string Property,
        object Value,
        string Range,
        Action<IServiceCollection> Register
    )
    {
        internal string Key => KeyOf(Type, Property, Value);
    }
}
