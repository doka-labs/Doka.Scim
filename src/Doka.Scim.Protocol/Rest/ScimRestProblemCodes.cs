namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     The values of the member <c>code</c> in the problem details of a REST channel. The type URI of such a problem
///     is <see cref="ScimRestChannelOptions.ProblemTypeBase" /> followed by the code.
/// </summary>
/// <remarks>
///     A problem that says no more than its status has the type <c>about:blank</c> and no code (RFC 9457 section
///     4.2.1). A denied request and a missing record are such problems, so an answer does not tell a hidden record
///     from a missing one.
/// </remarks>
[PublicAPI]
public static class ScimRestProblemCodes
{
    /// <summary>The body is a JSON object, but the channel cannot store it as a record (422).</summary>
    /// <remarks>
    ///     A field is unknown, has the wrong type or is missing, or SCIM refused the content of the record; then the
    ///     member <c>scimType</c> names the SCIM error keyword. The client corrects the record and sends it with a new
    ///     idempotency key, because the old key repeats this answer.
    /// </remarks>
    public const string InvalidRow = "invalid-row";

    /// <summary>The change would leave the record without its key (422).</summary>
    /// <remarks>
    ///     A merge patch sets the key field to null. The client leaves the key field out of the patch and sends it
    ///     with a new idempotency key.
    /// </remarks>
    public const string MissingKey = "missing-key";

    /// <summary>A member key of a group record matches no user (422).</summary>
    /// <remarks>
    ///     The channel finds no user with the key. The client creates the user first or removes the key from the list.
    ///     The answer releases the idempotency key, so the same request may follow with the same key.
    /// </remarks>
    public const string MissingMember = "missing-member";

    /// <summary>The body is no JSON, or no JSON object where the channel needs a record (400).</summary>
    /// <remarks>
    ///     The body is no well-formed UTF-8 or no JSON, or it is no object. The client corrects its serializer and
    ///     sends the request with a new idempotency key.
    /// </remarks>
    public const string MalformedBody = "malformed-body";

    /// <summary>The key matches several records (409).</summary>
    /// <remarks>
    ///     The channel never guesses between the records. An operator removes the key from all but one resource
    ///     through SCIM; the client may then repeat the request with the same idempotency key.
    /// </remarks>
    public const string AmbiguousKey = "ambiguous-key";

    /// <summary>The record changed while the request ran (409).</summary>
    /// <remarks>
    ///     Another writer changed the record between the read and the write, and nothing was written. The client may
    ///     repeat the request with the same idempotency key.
    /// </remarks>
    public const string ConcurrentChange = "concurrent-change";

    /// <summary>A channel with a higher rank wrote the current value of a field (409).</summary>
    /// <remarks>
    ///     The channel may not change the value that the other channel holds. The client leaves the field out, or the
    ///     value changes in the source that owns it.
    /// </remarks>
    public const string Outranked = "outranked";

    /// <summary>The request lacks the Idempotency-Key its method requires (400).</summary>
    /// <remarks>
    ///     A POST came without the header field. The client generates a random key, such as a UUID, and sends the
    ///     request again with it.
    /// </remarks>
    public const string IdempotencyKeyMissing = "idempotency-key-missing";

    /// <summary>The Idempotency-Key field is no structured field String (400).</summary>
    /// <remarks>
    ///     The header field occurs more than once or its value is not one quoted String. The client sends one field
    ///     line such as <c>Idempotency-Key: "8e03978e-40d5"</c>.
    /// </remarks>
    public const string IdempotencyKeyMalformed = "idempotency-key-malformed";

    /// <summary>The Idempotency-Key is empty or too long (400).</summary>
    /// <remarks>
    ///     The key is empty or longer than 255 characters. The client sends a key within these limits, such as a UUID.
    /// </remarks>
    public const string IdempotencyKeyUnacceptable = "idempotency-key-unacceptable";

    /// <summary>The Idempotency-Key was used for another request (422).</summary>
    /// <remarks>
    ///     The method, the resource type, the key of the record or the body differs from the first request. The client
    ///     sends a new request with a new key, and a retry with exactly the content of the first request.
    /// </remarks>
    public const string IdempotencyKeyReused = "idempotency-key-reused";

    /// <summary>The first request with the Idempotency-Key has no recorded answer (409).</summary>
    /// <remarks>
    ///     The first request still runs, or it ended and its answer could not be recorded. The code does not tell
    ///     which, nor whether the first write is stored. The client may repeat the request with the same key for as
    ///     long as the key is valid. When the code persists, it must not repeat the write, neither with a new key nor
    ///     after the key expired, before the owner of the record compared the current record, because that write could
    ///     undo a later change.
    /// </remarks>
    public const string IdempotencyKeyOutstanding = "idempotency-key-outstanding";

    /// <summary>The SCIM error keyword <c>invalidFilter</c>.</summary>
    /// <remarks>
    ///     A parameter of the list builds a filter that SCIM cannot evaluate. The client compares only mapped fields
    ///     that hold a single value.
    /// </remarks>
    public const string InvalidFilter = "invalid-filter";

    /// <summary>The SCIM error keyword <c>tooMany</c>.</summary>
    /// <remarks>
    ///     The list matches more records than the host permits. The client adds parameters that narrow the list.
    /// </remarks>
    public const string TooMany = "too-many";

    /// <summary>The SCIM error keyword <c>uniqueness</c>.</summary>
    /// <remarks>
    ///     A record with the key exists, or another record holds a value that must be unique, such as the user name;
    ///     the status is 409. The client changes the existing record with PUT or PATCH, or sends another value.
    /// </remarks>
    public const string Uniqueness = "uniqueness";

    /// <summary>The SCIM error keyword <c>mutability</c>.</summary>
    /// <remarks>
    ///     The refused content of a record arrives as <see cref="InvalidRow" /> with this keyword in <c>scimType</c>.
    ///     The client leaves the protected field at its stored value.
    /// </remarks>
    public const string Mutability = "mutability";

    /// <summary>The SCIM error keyword <c>invalidSyntax</c>.</summary>
    /// <remarks>
    ///     The refused content of a record arrives as <see cref="InvalidRow" /> with this keyword in <c>scimType</c>.
    ///     The client reads <c>detail</c> and corrects the request.
    /// </remarks>
    public const string InvalidSyntax = "invalid-syntax";

    /// <summary>The SCIM error keyword <c>invalidPath</c>.</summary>
    /// <remarks>
    ///     A mapped field leads to no attribute that SCIM accepts there. The client cannot repair this; the operator
    ///     of the host checks the record format.
    /// </remarks>
    public const string InvalidPath = "invalid-path";

    /// <summary>The SCIM error keyword <c>noTarget</c>.</summary>
    /// <remarks>
    ///     The refused content of a record arrives as <see cref="InvalidRow" /> with this keyword in <c>scimType</c>.
    ///     The client reads the record and sends the change for its current state.
    /// </remarks>
    public const string NoTarget = "no-target";

    /// <summary>The SCIM error keyword <c>invalidValue</c>.</summary>
    /// <remarks>
    ///     A parameter of the list has a value its field cannot hold. The client corrects the parameter. Refused
    ///     content of a record arrives as <see cref="InvalidRow" /> instead.
    /// </remarks>
    public const string InvalidValue = "invalid-value";

    /// <summary>The SCIM error keyword <c>sensitive</c>.</summary>
    /// <remarks>
    ///     A parameter of the list compares a value that must not appear in a URI; the status is 403. The client sends
    ///     the query without that parameter and treats the value as disclosed to logs on its way.
    /// </remarks>
    public const string Sensitive = "sensitive";

    /// <summary>The SCIM error keyword <c>invalidCursor</c>.</summary>
    /// <remarks>
    ///     The cursor does not belong to this list, a parameter changed, or the rights of the channel changed. The
    ///     client starts the list again without a cursor and discards the pages it already read.
    /// </remarks>
    public const string InvalidCursor = "invalid-cursor";

    /// <summary>The SCIM error keyword <c>expiredCursor</c>.</summary>
    /// <remarks>
    ///     The next page was requested after the lifetime of the cursor. The client starts the list again without a
    ///     cursor and discards the pages it already read.
    /// </remarks>
    public const string ExpiredCursor = "expired-cursor";

    /// <summary>The SCIM error keyword <c>invalidCount</c>.</summary>
    /// <remarks>
    ///     The value of <c>count</c> is no permitted number, or a later page names another count than the first one.
    ///     The client sends a permitted number, on a later page the one of the first page.
    /// </remarks>
    public const string InvalidCount = "invalid-count";

    /// <summary>Another SCIM error keyword, which the member <c>scimType</c> names.</summary>
    /// <remarks>
    ///     The host raised a keyword of its own, so only the operator of the host knows its meaning. The client treats
    ///     the request as refused and does not repeat it unchanged.
    /// </remarks>
    public const string ScimError = "scim-error";
}
