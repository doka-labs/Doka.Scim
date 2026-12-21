namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A serialization failure as every engine reports it through SQLSTATE 40001; the store treats it as a lost
/// inventory conflict, and <see cref="ScimRetryingExecutionStrategy" /> does not treat it as transient.
/// </summary>
internal sealed class ScimSerializationConflict : DbException
{
    public ScimSerializationConflict() : base("The test transaction lost a serialization conflict.") { }

    public override string SqlState => "40001";
}
