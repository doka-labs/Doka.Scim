namespace Doka.Scim.Protocol.Filters;

internal sealed record ScimFilterInstruction(
    ScimFilterCode Code,
    ScimBoundFilterPath? Path = null,
    Func<JsonElement, bool>? Match = null,
    int Jump = 0,
    bool UnassignedMatches = false
);
