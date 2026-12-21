namespace Doka.EntityFrameworkCore.Scim;

// WHY: Host saving callbacks can change the tracked write set after EF invokes injected save interceptors. Graph calls
// this check after all of them, and before each batch with the entries of that batch, so a change made during the
// save is still rejected before its command is sent. Graph rejects a save whose batch preparer or executor is replaced
// or decorated, so no save command bypasses these checks.
internal sealed class ScimReservationCommandInterceptor : IGraphSaveCommandsInterceptor
{
    public void SavingCommands(
        DbContext context
    ) => ScimReservationInterceptor.Validate(context);

    public void ExecutingBatch(
        DbContext context,
        IReadOnlyList<IUpdateEntry> entries
    ) => context
        .GetService<ScimCreateSession>()
        .ValidateEntries(context, entries);
}
