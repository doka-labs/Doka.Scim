namespace Doka.Scim.Protocol.Admission;

/// <summary>Names which hosts draw on one admission budget.</summary>
[PublicAPI]
public enum ScimAdmissionScope
{
    /// <summary>The budget belongs to one running host.</summary>
    Host,

    /// <summary>All hosts of the installation share the budget.</summary>
    Installation,
}
