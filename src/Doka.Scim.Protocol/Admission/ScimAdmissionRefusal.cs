namespace Doka.Scim.Protocol.Admission;

/// <summary>Names why a coordinator refused a permit.</summary>
internal enum ScimAdmissionRefusal
{
    /// <summary>The capacity was occupied and the caller could not wait.</summary>
    Occupied,

    /// <summary>The capacity was occupied and the queue was full.</summary>
    QueueFull,

    /// <summary>The caller waited until its wait ended.</summary>
    Expired,

    /// <summary>The shared state could not be updated against concurrent hosts.</summary>
    Contended,
}
