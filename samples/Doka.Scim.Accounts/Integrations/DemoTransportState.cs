namespace Doka.Scim.Accounts.Integrations;

internal sealed class DemoTransportState
{
    private int _remaining;

    public DemoTransportState(
        bool loseFirstAcknowledgement
    )
    {
        _remaining = loseFirstAcknowledgement
            ? 1
            : 0;
    }

    internal bool LoseAcknowledgement() => Interlocked.Exchange(ref _remaining, 0) != 0;
}
