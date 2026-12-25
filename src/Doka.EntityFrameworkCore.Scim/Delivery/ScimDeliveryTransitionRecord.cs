namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeliveryTransitionRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeliveryTransitionRecord : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimDeliveryTransitionRecord(
        string id,
        string message
    )
    {
        Id = id;
        Message = message;
    }

    internal string Id { get; init; }
    internal string Message { get; init; }
    internal long Number { get; init; }
    internal ScimDeliveryState State { get; init; }
    internal int Attempts { get; init; }
    internal string? Reason { get; init; }
    internal bool Uncertain { get; init; }
    internal long Occurred { get; init; }

    /// <summary>Records the current state of a message in the unit that stores this state.</summary>
    internal static void Stage(
        DbContext context,
        ScimCreateSession session,
        ScimDeliveryMessage message,
        long now
    ) => session.Approve(
        context.Add(
            new ScimDeliveryTransitionRecord(
                id: Guid
                    .NewGuid()
                    .ToString("N"),
                message: message.Id)
            {
                // WHY: The message version grows with every stored change, so it orders the transitions of a message.
                Number = message.Version,
                State = message.State,
                Attempts = message.Attempts,
                Reason = message.OutcomeReason,
                Uncertain = message.Uncertain,
                Occurred = now,
            }));

    internal ScimDeliveryTransition Public() => new(
        State.ToString(),
        Attempts,
        Reason,
        Uncertain,
        new DateTimeOffset(Occurred, TimeSpan.Zero));
}
