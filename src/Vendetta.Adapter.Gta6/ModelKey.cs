using System.Text;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// GTA 6 model keys: the low 64 bits of MurmurHash3 x64_128 (seed 0) of the lowercase model name.
/// GET_ENTITY_MODEL returns their low 32 bits.
/// </summary>
public static class ModelKey
{
    private const ulong C1 = 0x87c37b91114253d5UL;
    private const ulong C2 = 0x4cf5ad432745937fUL;

    public static ulong Of(string modelName)
    {
        byte[] data = Encoding.UTF8.GetBytes((modelName ?? string.Empty).Trim().ToLowerInvariant());
        return Murmur3Low64(data);
    }

    /// <summary>What GET_ENTITY_MODEL gives for a ped of this model.</summary>
    public static uint Short(ulong key) => unchecked((uint)key);

    internal static ulong Murmur3Low64(byte[] data)
    {
        int length = data.Length;
        int blocks = length / 16;
        ulong h1 = 0;
        ulong h2 = 0;
        unchecked
        {
            for (int i = 0; i < blocks; i++)
            {
                ulong k1 = ReadUInt64(data, i * 16);
                ulong k2 = ReadUInt64(data, (i * 16) + 8);

                k1 *= C1;
                k1 = Rotl(k1, 31);
                k1 *= C2;
                h1 ^= k1;
                h1 = Rotl(h1, 27);
                h1 += h2;
                h1 = (h1 * 5) + 0x52dce729;

                k2 *= C2;
                k2 = Rotl(k2, 33);
                k2 *= C1;
                h2 ^= k2;
                h2 = Rotl(h2, 31);
                h2 += h1;
                h2 = (h2 * 5) + 0x38495ab5;
            }

            int tail = blocks * 16;
            int rest = length - tail;
            ulong t1 = 0;
            ulong t2 = 0;
            for (int i = rest - 1; i >= 8; i--)
            {
                t2 ^= (ulong)data[tail + i] << ((i - 8) * 8);
            }

            if (rest > 8)
            {
                t2 *= C2;
                t2 = Rotl(t2, 33);
                t2 *= C1;
                h2 ^= t2;
            }

            for (int i = (rest > 8 ? 8 : rest) - 1; i >= 0; i--)
            {
                t1 ^= (ulong)data[tail + i] << (i * 8);
            }

            if (rest > 0)
            {
                t1 *= C1;
                t1 = Rotl(t1, 31);
                t1 *= C2;
                h1 ^= t1;
            }

            h1 ^= (ulong)length;
            h2 ^= (ulong)length;
            h1 += h2;
            h2 += h1;
            h1 = Mix(h1);
            h2 = Mix(h2);
            h1 += h2;
        }

        return h1;
    }

    private static ulong ReadUInt64(byte[] data, int offset)
    {
        ulong value = 0;
        for (int i = 7; i >= 0; i--)
        {
            value = (value << 8) | data[offset + i];
        }

        return value;
    }

    private static ulong Rotl(ulong x, int r) => (x << r) | (x >> (64 - r));

    private static ulong Mix(ulong k)
    {
        unchecked
        {
            k ^= k >> 33;
            k *= 0xff51afd7ed558ccdUL;
            k ^= k >> 33;
            k *= 0xc4ceb9fe1a85ec53UL;
            k ^= k >> 33;
            return k;
        }
    }
}
