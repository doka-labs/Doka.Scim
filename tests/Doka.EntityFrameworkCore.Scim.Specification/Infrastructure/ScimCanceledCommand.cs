namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A database failure like the one SqlClient reports for a command canceled through its token.</summary>
internal sealed class ScimCanceledCommand : DbException
{
    public ScimCanceledCommand() : base("Operation cancelled by user.") { }
}
