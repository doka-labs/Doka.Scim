namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Counts the Enterprise <c>costCenter</c> and <c>department</c> attribute rows a context materializes.
/// </summary>
internal sealed class ScimMaterializationCounter : IMaterializationInterceptor
{
    private int _costCenters;
    private int _departments;

    internal int CostCenters => Volatile.Read(ref _costCenters);

    internal int Departments => Volatile.Read(ref _departments);

    public object InitializedInstance(
        MaterializationInterceptionData data,
        object entity
    )
    {
        if (entity is ScimAttributeRecord { AttributePath: "costCenter" })
        {
            Interlocked.Increment(ref _costCenters);
        }

        if (entity is ScimAttributeRecord { AttributePath: "department" })
        {
            Interlocked.Increment(ref _departments);
        }

        return entity;
    }

    /// <summary>Starts counting from zero.</summary>
    internal void Reset()
    {
        Interlocked.Exchange(ref _costCenters, 0);
        Interlocked.Exchange(ref _departments, 0);
    }
}
