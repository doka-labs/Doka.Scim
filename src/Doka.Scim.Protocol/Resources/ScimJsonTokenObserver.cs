namespace Doka.Scim.Protocol.Resources;

internal delegate void ScimJsonTokenObserver(
    in Utf8JsonReader reader
);
