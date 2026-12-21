using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Search;

internal sealed class CursorTestProtector : IDataProtector
{
    private readonly IDataProtector _inner;

    public CursorTestProtector(
        IDataProtector inner
    )
    {
        _inner = inner;
    }

    public IDataProtector CreateProtector(
        string purpose
    ) => new CursorTestProtector(_inner.CreateProtector(purpose));

    public byte[] Protect(
        byte[] plaintext
    ) => [0x23, .. _inner.Protect(plaintext)];

    public byte[] Unprotect(
        byte[] protectedData
    ) => protectedData is [0x23, ..]
        ? _inner.Unprotect(protectedData[1..])
        : throw new CryptographicException();
}
