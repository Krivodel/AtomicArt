using System.Buffers.Binary;
using System.Security.Cryptography;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GenerationImageIdentity
{
    internal static Guid Create(Guid firstItemId, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        if (index == 0)
        {
            return firstItemId;
        }

        Span<byte> source = stackalloc byte[20];
        firstItemId.TryWriteBytes(source);
        BinaryPrimitives.WriteInt32LittleEndian(source[16..], index);
        byte[] hash = SHA256.HashData(source);

        return new Guid(hash.AsSpan(0, 16));
    }
}
