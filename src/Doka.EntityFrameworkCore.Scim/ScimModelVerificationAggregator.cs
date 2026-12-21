namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimModelVerificationAggregator : InterceptorAggregator<ScimModelVerification>
{
    protected override ScimModelVerification CreateChain(
        IEnumerable<ScimModelVerification> interceptors
    ) => interceptors.Single();
}
