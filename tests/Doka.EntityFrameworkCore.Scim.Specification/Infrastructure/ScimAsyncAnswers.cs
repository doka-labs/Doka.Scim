namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Reads the answers of an asynchronous request and ends the case with the received answer when it is another one.
/// </summary>
internal static class ScimAsyncAnswers
{
    /// <summary>Returns the transaction of a request the provider accepted for asynchronous execution.</summary>
    internal static async Task<string> AcceptedTransactionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        if (response.StatusCode != HttpStatusCode.Accepted
            || !response.Headers.TryGetValues("Set-Txn", out var transactions))
        {
            throw await UnexpectedAsync("an accepted request with Set-Txn", response, cancellationToken);
        }

        return transactions.Single();
    }

    /// <summary>Returns the security event token of a completed result.</summary>
    internal static async Task<string> CompletionTokenAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        if (response.StatusCode != HttpStatusCode.OK
            || response.Content.Headers.ContentType?.MediaType != "application/secevent+jwt")
        {
            throw await UnexpectedAsync("a completion token", response, cancellationToken);
        }

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    // WHY: A SCIM error body holds only client-safe text and names the limit that answered; any other body can carry
    // resource data or a token, so its media type alone is reported.
    private static async Task<InvalidOperationException> UnexpectedAsync(
        string expected,
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var problem = !response.IsSuccessStatusCode && mediaType == "application/scim+json"
            ? await response.Content.ReadAsStringAsync(cancellationToken)
            : mediaType ?? "no body";

        return new InvalidOperationException(
            FormattableString.Invariant($"Expected {expected}, got {(int)response.StatusCode}: {problem}"));
    }
}
