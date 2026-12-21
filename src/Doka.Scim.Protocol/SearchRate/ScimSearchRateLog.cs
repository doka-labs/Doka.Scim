namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchRateLog
{
    [LoggerMessage(4010, LogLevel.Warning, "Search rate coordination entered bounded instance emergency mode.")]
    internal static partial void Emergency(
        ILogger logger
    );

    [LoggerMessage(4011, LogLevel.Information, "Search rate coordination recovered the verified installation budget.")]
    internal static partial void Recovered(
        ILogger logger
    );
}
