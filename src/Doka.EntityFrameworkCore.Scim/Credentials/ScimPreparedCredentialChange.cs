namespace Doka.EntityFrameworkCore.Scim;

/// <summary>A checked password assignment with its derived verifier, or a removal without one.</summary>
/// <param name="Verifier">The derived verifier, or null when the assignment removes the password.</param>
/// <param name="Inputs">The submitted values the policy accepted.</param>
/// <param name="Context">The context values the policy compared them with.</param>
internal sealed record ScimPreparedCredentialChange(
    ScimPasswordVerifier? Verifier,
    ImmutableArray<ScimWriteOnlyInput> Inputs,
    IReadOnlyList<string> Context
)
{
    // WHY: The generated text would name every member, and the inputs hold the submitted password.
    /// <summary>Returns the type name without any value.</summary>
    public override string ToString() => nameof(ScimPreparedCredentialChange);
}
