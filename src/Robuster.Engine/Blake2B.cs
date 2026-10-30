using System.Buffers;
using SpaceWizards.Sodium;

namespace Robuster.Engine;

public static class Blake2B
{
    public static byte[] Hash(ReadOnlySpan<byte> data, int outputLength = 32)
    {
        var result = new byte[outputLength];
        CryptoGenericHashBlake2B.Hash(result, data, ReadOnlySpan<byte>.Empty);
        return result;
    }

    public static byte[] HashStream(Stream stream, int outputLength = 32)
    {
        CryptoGenericHashBlake2B.State state;
        var pool = ArrayPool<byte>.Shared.Rent(65536);

        CryptoGenericHashBlake2B.Init(ref state, ReadOnlySpan<byte>.Empty, outputLength);

        while (true)
        {
            var read = stream.Read(pool, 0, pool.Length);
            if (read == 0)
                break;

            var readData = pool.AsSpan(0, read);
            CryptoGenericHashBlake2B.Update(ref state, readData);
        }

        ArrayPool<byte>.Shared.Return(pool);

        var result = new byte[outputLength];
        CryptoGenericHashBlake2B.Final(ref state, result);

        return result;
    }
}
