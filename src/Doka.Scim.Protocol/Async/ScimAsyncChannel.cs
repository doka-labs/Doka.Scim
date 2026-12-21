namespace Doka.Scim.Protocol.Async;

/// <summary>
///     What a channel that offers asynchronous execution passes to the acceptance of a request: its reception,
///     its admission, its preferences and the route it arrived at.
/// </summary>
/// <param name="Reception">Gets the reception of the request; called once, where the wait starts.</param>
/// <param name="Admission">Gets the coordinator that admits each step of the acceptance; called per step.</param>
/// <param name="Prefer">The Prefer field values of the request, split at their commas.</param>
/// <param name="Route">The route pattern of the endpoint that serves the request, or null.</param>
internal sealed record ScimAsyncChannel(
    Func<ScimAsyncReception> Reception,
    Func<IScimAdmissionCoordinator> Admission,
    string[] Prefer,
    string? Route
);
