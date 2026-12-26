namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimPepperMessage
{
    private static readonly UTF8Encoding s_utf8 = new(false, true);

    internal static void Compute(
        ScimPasswordPepperKey key,
        string context,
        ReadOnlySpan<byte> prepared,
        Span<byte> mac
    )
    {
        var purpose = "Doka.Scim.PasswordPepper"u8;
        var contextLength = s_utf8.GetByteCount(context);
        var message = new byte[checked(purpose.Length + 1 + 4 + contextLength + 4 + prepared.Length)];
        try
        {
            var tail = message.AsSpan();
            purpose.CopyTo(tail);
            tail = tail[purpose.Length..];
            tail[0] = 1;
            BinaryPrimitives.WriteInt32BigEndian(tail[1..], contextLength);
            tail = tail[5..];
            s_utf8.GetBytes(context, tail[..contextLength]);
            tail = tail[contextLength..];
            BinaryPrimitives.WriteInt32BigEndian(tail, prepared.Length);
            prepared.CopyTo(tail[4..]);
            key.ComputeMac(message, mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(message);
        }
    }
}
