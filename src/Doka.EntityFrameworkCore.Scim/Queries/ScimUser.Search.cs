namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimUser
{
    /// <summary>Scalar sequence of the prepared account name.</summary>
    public string UserNameMatch { get; internal set; } = string.Empty;

    /// <summary>Unicode sort key of the prepared account name.</summary>
    public string UserNameSort { get; internal set; } = string.Empty;

    /// <summary>Leading order bytes of the account name.</summary>
    public long UserNameBucket { get; internal set; }
}
