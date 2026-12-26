namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reports subject locations that an error answer leaves out because a check failed.</summary>
internal static partial class ScimSubjectLocationLog
{
    /// <summary>Logs the cause unless it is an ordinary refusal of the caller or the request.</summary>
    /// <remarks>
    ///     WHY: The answer already has its error, and a second failure must not replace it. A refusal below 500
    ///     says that the caller may not learn the location; a failure from 500 on is a fault the operator has to see.
    /// </remarks>
    internal static void Omitted(
        ScimOperationContext context,
        Exception cause
    )
    {
        if (cause is ScimProtocolException { Status: < ScimHttpStatusCodes.InternalServerError })
        {
            return;
        }

        CheckFailed(
            context
                .Services
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(ScimSubjectLocationLog)),
            cause);
    }

    [LoggerMessage(
        EventId = 4021,
        EventName = "ScimSubjectLocationOmitted",
        Level = LogLevel.Warning,
        Message = "The location of the caller's bound SCIM resource could not be checked; the error answer omits it.")]
    private static partial void CheckFailed(
        ILogger logger,
        Exception error
    );
}
