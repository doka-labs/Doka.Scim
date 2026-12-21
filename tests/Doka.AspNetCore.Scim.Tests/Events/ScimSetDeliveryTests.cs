using System.Collections.Immutable;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Patch;
using Microsoft.IdentityModel.Tokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimProvisioningScope s_source = new("normal", "source", "actor");

    private static string? Text(
        JsonElement element,
        string name
    ) => element
        .GetProperty(name)
        .GetString();

    private static string? SubjectUri(
        JsonElement claims
    ) => Text(claims.GetProperty("sub_id"), "uri");

    private static string ResourceId(
        JsonElement resource
    ) => Text(resource, "id") ?? throw new InvalidOperationException("The resource has no id.");

    private static T Arranged<T>(
        T? value
    )
        where T : class => value
        ?? throw new InvalidOperationException("The arranged step produced no " + typeof(T).Name + ".");

    private static void Arranged(
        bool condition,
        string expectation
    )
    {
        if (!condition)
        {
            throw new InvalidOperationException("The arranged step did not hold: " + expectation);
        }
    }

    private static async Task ArrangeRefusalAsync(
        Func<Task> request,
        int status
    )
    {
        try
        {
            await request();
        }
        catch (ScimProtocolException refusal) when (refusal.Status == status)
        {
            return;
        }

        throw new InvalidOperationException(
            FormattableString.Invariant($"The arranged request was not refused with {status}."));
    }

    private static async Task ArrangeFailureAsync<TException>(
        Func<Task> request
    )
        where TException : Exception
    {
        try
        {
            await request();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException("The arranged request did not fail with " + typeof(TException).Name + ".");
    }

    private static async Task<JsonElement> ClaimsAsync(
        string? token,
        SecurityKey key,
        ScimSetEventPolicy? eventPolicy
    ) => token is null
        ? default
        : await ScimSetCodec.VerifyAsync(token, "issuer", "audience", key, eventPolicy: eventPolicy);

    private static Task<JsonElement> ClaimsAsync(
        string? token,
        SecurityKey key
    ) => ClaimsAsync(token, key, null);

    private static ScimResourceInput UserInput(
        string json
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), ScimIdentityResourceTypes.User);

    private static ImmutableArray<ScimPatchOperation> UserPatch(
        string json
    ) => ScimPatchParser.Parse(Encoding.UTF8.GetBytes(json), ScimIdentityResourceTypes.User);
}
