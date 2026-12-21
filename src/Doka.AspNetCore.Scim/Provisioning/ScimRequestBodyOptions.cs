namespace Doka.AspNetCore.Scim.Provisioning;

/// <summary>Sets the receive timeout and the maximum JSON container depth for incoming SCIM bodies.</summary>
[PublicAPI]
public sealed class ScimRequestBodyOptions
{
    private static readonly ScimRequestBodyOptions s_defaults = new();

    /// <summary>Maximum simultaneous JSON objects and arrays in a decoded incoming SCIM body.</summary>
    public int MaximumJsonDepth
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 64;

    /// <summary>Bounds each complete PATCH path after JSON decoding, including paths in Bulk parts.</summary>
    public ScimFilterLimits PatchPathLimits
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = new();

    /// <summary>Maximum operations within one PATCH, including each PATCH inside Bulk.</summary>
    public int MaximumPatchOperations
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = ScimPatchParser.DefaultMaximumOperations;

    /// <summary>Maximum time from the first body read through the final verified decoding stage.</summary>
    public TimeSpan MaximumReceptionTime { get; init; } = TimeSpan.FromSeconds(300);

    /// <summary>Resolves the host-specific maximum container depth for the current request.</summary>
    public static int GetMaximumJsonDepth(
        HttpContext context
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        return GetMaximumJsonDepth(ScimHttpOperationContext.For(context));
    }

    internal static int GetMaximumJsonDepth(
        ScimOperationContext context
    ) => ForRequest(context)
        .MaximumJsonDepth;

    /// <summary>Gets the decoding limits of the current operation.</summary>
    internal static ScimBodyLimits LimitsFor(
        ScimOperationContext context
    )
    {
        var options = ForRequest(context);

        return new ScimBodyLimits(options.MaximumJsonDepth, options.MaximumPatchOperations, options.PatchPathLimits);
    }

    internal static ScimRequestBodyOptions ForRequest(
        HttpContext context
    ) => ForRequest(ScimHttpOperationContext.For(context));

    internal static ScimRequestBodyOptions ForRequest(
        ScimOperationContext context
    )
    {
        if (context.Get<ScimRequestBodyOptions>() is { } existing)
        {
            return existing;
        }

        var options = context.Services.GetService<ScimRequestBodyOptions>() ?? s_defaults;
        context.Set(options);

        return options;
    }
}
