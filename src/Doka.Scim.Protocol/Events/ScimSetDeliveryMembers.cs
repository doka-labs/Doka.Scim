namespace Doka.Scim.Protocol.Events;

/// <summary>The members of the push and poll delivery messages of RFC 8935 and RFC 8936.</summary>
[PublicAPI]
public static class ScimSetDeliveryMembers
{
    /// <summary>The error code of a rejected Security Event Token.</summary>
    public const string Error = "err";

    /// <summary>The description of a rejected Security Event Token.</summary>
    public const string Description = "description";

    /// <summary>The maximum number of Security Event Tokens a poll returns.</summary>
    public const string MaxEvents = "maxEvents";

    /// <summary>Whether a poll returns without waiting for Security Event Tokens.</summary>
    public const string ReturnImmediately = "returnImmediately";

    /// <summary>The Security Event Tokens a poll acknowledges.</summary>
    public const string Acknowledgments = "ack";

    /// <summary>The Security Event Tokens a poll rejects, with their errors.</summary>
    public const string SetErrors = "setErrs";

    /// <summary>The Security Event Tokens a poll response carries.</summary>
    public const string Sets = "sets";

    /// <summary>Whether more Security Event Tokens are available.</summary>
    public const string MoreAvailable = "moreAvailable";
}
