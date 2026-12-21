namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimUser
{
    /// <summary>Gets the source inventory's structured verifier when a password has been assigned.</summary>
    [JsonIgnore]
    public ScimPasswordVerifier? PasswordVerifier { get; internal set; }
}
