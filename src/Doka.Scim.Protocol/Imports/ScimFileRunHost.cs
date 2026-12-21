namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     What a run of a file channel needs from the job that runs it: the caller, the services and the catalog.
/// </summary>
/// <remarks>
///     The caller is the identity of the file channel. The access resolver of the host maps it to the inventory,
///     and its configured channel decides what the run may do.
/// </remarks>
[PublicAPI]
public sealed class ScimFileRunHost
{
    /// <summary>Describes the job that runs the file channel.</summary>
    /// <param name="caller">The identity of the file channel.</param>
    /// <param name="services">The services of the job's scope.</param>
    /// <param name="catalog">The resource catalog the channel's field paths resolve against.</param>
    /// <param name="admission">The coordinator that admits the work of every SCIM operation of the run.</param>
    public ScimFileRunHost(
        ClaimsPrincipal caller,
        IServiceProvider services,
        ScimResourceCatalog catalog,
        IScimAdmissionCoordinator admission
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(admission);
        Caller = caller;
        Services = services;
        Catalog = catalog;
        Admission = admission;
    }

    /// <summary>Gets the identity of the file channel.</summary>
    public ClaimsPrincipal Caller { get; }

    /// <summary>Gets the services of the job's scope.</summary>
    public IServiceProvider Services { get; }

    /// <summary>Gets the resource catalog of the run.</summary>
    public ScimResourceCatalog Catalog { get; }

    /// <summary>Gets the coordinator that admits the work of every SCIM operation of the run.</summary>
    public IScimAdmissionCoordinator Admission { get; }

    /// <summary>Gets the largest JSON depth of a record and of the SCIM bodies the run builds from it.</summary>
    public int MaximumJsonDepth
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 2);
            field = value;
        }
    } = 64;
}
