namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Records the text of every reader command a context executes.</summary>
internal sealed class ScimQueryObserver : DbCommandInterceptor
{
    internal List<string> Reads { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Reads.Add(command.CommandText);
        return new ValueTask<InterceptionResult<DbDataReader>>(result);
    }
}
