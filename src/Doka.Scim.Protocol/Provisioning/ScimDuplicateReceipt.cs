namespace Doka.Scim.Protocol.Provisioning;

internal sealed class ScimDuplicateReceipt
{
    private readonly HashSet<int> _parts = [];
    private readonly ScimDuplicateUse _usage;
    private bool _envelope;

    public ScimDuplicateReceipt(
        ScimDuplicateUse usage
    )
    {
        _usage = usage;
    }

    internal void Observe(
        int? part
    )
    {
        if (part is { } index)
        {
            _parts.Add(index);
        }
        else
        {
            _envelope = true;
        }
    }

    internal ScimDuplicateUse? ForPart(
        int? part
    ) => _envelope || (part is { } index && _parts.Contains(index))
        ? _usage
        : null;
}
