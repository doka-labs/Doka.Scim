namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic specification would exist once per server type; the cases share one instance.
internal static class ScimTargetDeliveryValues
{
    internal static readonly ScimProvisioningScope Scope = new("tenant", "idp", "actor");

    /// <summary>Ends every request with its own timeout, because the server behind it never answers.</summary>
    internal static readonly HttpClient SilentClient = new(new SilentServer())
    {
        Timeout = TimeSpan.FromMilliseconds(20),
    };

    private sealed class SilentServer : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
