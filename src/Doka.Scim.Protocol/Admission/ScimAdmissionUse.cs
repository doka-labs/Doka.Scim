namespace Doka.Scim.Protocol.Admission;

/// <summary>States what an occupied permit covers, so that diagnosis can tell the kinds of active work apart.</summary>
/// <remarks>
///     The use never changes how much capacity a permit takes: every permit occupies one unit of the same budget.
///     A stored permit without a use, or with a value this version does not define, reads as
/// <see cref="Request" />.
/// </remarks>
[PublicAPI]
public enum ScimAdmissionUse
{
    /// <summary>One logical operation of an HTTP request, including one operation of a Bulk request.</summary>
    Request = 0,

    /// <summary>Execution of durably accepted asynchronous work by the background worker.</summary>
    Worker = 1,

    /// <summary>The single reservation a serial Bulk request holds for all of its operations.</summary>
    SerialReservation = 2,
}
