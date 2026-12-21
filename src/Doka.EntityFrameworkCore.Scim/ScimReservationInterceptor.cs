namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimReservationInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result
    )
    {
        Validate(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Validate(eventData.Context);
        return ValueTask.FromResult(result);
    }

    internal static void Validate(
        DbContext? context
    )
    {
        if (context is null)
        {
            return;
        }

        context
            .GetService<ScimCreateSession>()
            .Validate(context);
    }
}
