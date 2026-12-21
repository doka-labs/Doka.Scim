namespace Doka.Scim.Protocol.Admission;

/// <summary>Holds capacity through the actual operation and supports asynchronous store-backed release.</summary>
[PublicAPI]
public interface IScimAdmissionLease : IDisposable, IAsyncDisposable;
