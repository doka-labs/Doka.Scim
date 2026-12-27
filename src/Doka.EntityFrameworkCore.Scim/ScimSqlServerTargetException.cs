namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Reports that the SCIM model cannot be bound to the SQL Server level EF generates SQL for. The type lets a
///     readiness check tell this refusal from every other error of the model.
/// </summary>
internal sealed class ScimSqlServerTargetException : InvalidOperationException
{
    public ScimSqlServerTargetException(
        string message,
        int? level
    ) : base(message)
    {
        Level = level;
    }

    /// <summary>Gets the level EF generates SQL for, or null when EF does not report one.</summary>
    internal int? Level { get; }
}
