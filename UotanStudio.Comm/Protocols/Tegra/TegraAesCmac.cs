using System.Security.Cryptography;

namespace UotanStudio.Comm.Protocols.Tegra;

/// <summary>
/// Computes the AES-128 CMAC the Tegra boot ROM expects in an RCM message header, using the fixed 16-byte zero key
/// the vendor tool passes for every host message.
/// <para>计算 Tegra boot ROM 在 RCM 消息头部期望的 AES-128 CMAC；密钥为厂商工具对每条主机消息使用的固定 16 字节全零密钥。</para>
/// </summary>
internal static class TegraAesCmac
{
    private const byte ReductionConstant = 0x87;

    /// <summary>
    /// Computes the CMAC of a signed region with the fixed zero key and writes the 16-byte result.
    /// <para>用固定零密钥计算签名区的 CMAC 并写出 16 字节结果。</para>
    /// </summary>
    /// <param name="data">The bytes the CMAC covers. <para>CMAC 覆盖的字节。</para></param>
    /// <param name="destination">The 16-byte destination. <para>16 字节目标缓冲区。</para></param>
    public static void ComputeZeroKey(ReadOnlySpan<byte> data, Span<byte> destination)
    {
        Span<byte> key = stackalloc byte[TegraConstants.AesBlockSize];
        key.Clear();
        Compute(key, data, destination);
    }

    /// <summary>
    /// Computes the AES-128 CMAC of <paramref name="data"/> under <paramref name="key"/>.
    /// <para>计算 <paramref name="data"/> 在 <paramref name="key"/> 下的 AES-128 CMAC。</para>
    /// </summary>
    /// <param name="key">The 16-byte AES-128 key. <para>16 字节 AES-128 密钥。</para></param>
    /// <param name="data">The bytes the CMAC covers. <para>CMAC 覆盖的字节。</para></param>
    /// <param name="destination">The 16-byte destination. <para>16 字节目标缓冲区。</para></param>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not 16 bytes, or <paramref name="destination"/>
    /// is shorter than 16 bytes. <para><paramref name="key"/> 不是 16 字节，或 <paramref name="destination"/> 短于
    /// 16 字节。</para></exception>
    public static void Compute(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data, Span<byte> destination)
    {
        if (key.Length != TegraConstants.AesBlockSize)
        {
            throw new ArgumentException(
                $"An AES-CMAC key is exactly {TegraConstants.AesBlockSize} bytes, but {key.Length} were supplied.",
                nameof(key));
        }

        if (destination.Length < TegraConstants.AesBlockSize)
        {
            throw new ArgumentException(
                $"An AES-CMAC result needs {TegraConstants.AesBlockSize} bytes, but {destination.Length} were supplied.",
                nameof(destination));
        }

        var blockSize = TegraConstants.AesBlockSize;
        using var aes = Aes.Create();
        aes.Key = key.ToArray();

        Span<byte> zero = stackalloc byte[blockSize];
        zero.Clear();
        Span<byte> subkeySeed = stackalloc byte[blockSize];
        aes.EncryptEcb(zero, subkeySeed, PaddingMode.None);
        Span<byte> firstSubkey = stackalloc byte[blockSize];
        ShiftLeft(subkeySeed, firstSubkey, (subkeySeed[0] & 0x80) != 0);
        Span<byte> secondSubkey = stackalloc byte[blockSize];
        ShiftLeft(firstSubkey, secondSubkey, (firstSubkey[0] & 0x80) != 0);

        var blockCount = data.IsEmpty ? 1 : (data.Length + blockSize - 1) / blockSize;
        var complete = !data.IsEmpty && data.Length % blockSize == 0;
        Span<byte> state = stackalloc byte[blockSize];
        state.Clear();
        Span<byte> scratch = stackalloc byte[blockSize];
        for (var index = 0; index < blockCount - 1; index++)
        {
            Xor(state, data.Slice(index * blockSize, blockSize), scratch);
            aes.EncryptEcb(scratch, state, PaddingMode.None);
        }

        Span<byte> last = stackalloc byte[blockSize];
        last.Clear();
        var lastOffset = (blockCount - 1) * blockSize;
        if (complete)
        {
            data.Slice(lastOffset, blockSize).CopyTo(last);
            Xor(last, firstSubkey, last);
        }
        else
        {
            var remaining = data.Length - lastOffset;
            if (remaining > 0)
            {
                data.Slice(lastOffset, remaining).CopyTo(last);
            }

            last[remaining] = 0x80;
            Xor(last, secondSubkey, last);
        }

        Xor(state, last, scratch);
        aes.EncryptEcb(scratch, state, PaddingMode.None);
        state.CopyTo(destination);
    }

    private static void ShiftLeft(ReadOnlySpan<byte> input, Span<byte> output, bool carryOut)
    {
        byte carry = 0;
        for (var index = input.Length - 1; index >= 0; index--)
        {
            var value = input[index];
            output[index] = (byte)((value << 1) | carry);
            carry = (byte)(value >> 7);
        }

        if (carryOut)
        {
            output[input.Length - 1] ^= ReductionConstant;
        }
    }

    private static void Xor(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, Span<byte> destination)
    {
        for (var index = 0; index < destination.Length; index++)
        {
            destination[index] = (byte)(left[index] ^ right[index]);
        }
    }
}