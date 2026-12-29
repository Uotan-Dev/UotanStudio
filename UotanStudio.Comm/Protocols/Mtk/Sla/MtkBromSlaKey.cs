using System.Numerics;
using System.Security.Cryptography;

namespace UotanStudio.Comm.Protocols.Mtk.Sla;

/// <summary>
/// One RSA key pair used to answer a Boot ROM SLA challenge with the MTK byte-swapped
/// <c>00 01 FF..FF 00 challenge</c> signature layout.
/// <para>用于按 MTK 字节交换后的 <c>00 01 FF..FF 00 challenge</c> 布局签署 Boot ROM SLA
/// 挑战的一组 RSA 密钥参数。</para>
/// </summary>
public sealed class MtkBromSlaKey
{
    /// <summary>
    /// Creates a validated key from its modulus and private exponent.
    /// <para>由模数与私钥指数创建经过校验的密钥。</para>
    /// </summary>
    /// <param name="name">Human-readable key identifier used in diagnostics.
    /// <para>用于诊断输出的可读密钥标识。</para></param>
    /// <param name="modulus">Positive RSA modulus, at least 512 bits.
    /// <para>正 RSA 模数，至少 512 位。</para></param>
    /// <param name="privateExponent">Positive RSA private exponent greater than one.
    /// <para>大于 1 的正 RSA 私钥指数。</para></param>
    /// <exception cref="ArgumentException">A parameter is invalid.
    /// <para>参数无效。</para></exception>
    public MtkBromSlaKey(string name, BigInteger modulus, BigInteger privateExponent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (modulus.Sign <= 0 || modulus.GetBitLength() < 512)
        {
            throw new ArgumentException("The RSA modulus must be positive and at least 512 bits.", nameof(modulus));
        }

        if (privateExponent <= BigInteger.One)
        {
            throw new ArgumentException("The RSA private exponent must be greater than one.", nameof(privateExponent));
        }

        Name = name;
        Modulus = modulus;
        PrivateExponent = privateExponent;
        ResponseLength = modulus.GetByteCount(isUnsigned: true);
    }

    /// <summary>Gets the diagnostic key identifier. <para>获取诊断用密钥标识。</para></summary>
    public string Name { get; }

    /// <summary>Gets the RSA modulus. <para>获取 RSA 模数。</para></summary>
    public BigInteger Modulus { get; }

    /// <summary>Gets the RSA private exponent. <para>获取 RSA 私钥指数。</para></summary>
    public BigInteger PrivateExponent { get; }

    /// <summary>Gets the expected response length in bytes, equal to the modulus byte length.
    /// <para>获取应答字节长度，等于模数字节长度。</para></summary>
    public int ResponseLength { get; }

    /// <summary>
    /// Computes the byte-swapped RSA signature for a Boot ROM SLA challenge.
    /// <para>计算 Boot ROM SLA 挑战对应的字节交换 RSA 签名。</para>
    /// </summary>
    /// <remarks>
    /// The Boot ROM delivers the challenge in swapped 16-bit words; the host swaps it back before
    /// signing <c>00 01 FF.. 00 challenge</c> with the private exponent, then swaps the resulting
    /// signature words and sends the fixed modulus-length buffer.
    /// <para>Boot ROM 以 16 位字交换序下发挑战；主机先还原字节序，再用私钥指数签署
    /// <c>00 01 FF.. 00 challenge</c>，最后交换签名字节序并发送定长的模长缓冲区。</para>
    /// </remarks>
    /// <param name="challenge">The device challenge, 16 to 4096 bytes.
    /// <para>设备挑战，16 到 4096 字节。</para></param>
    /// <returns>The modulus-length response to send to the Boot ROM.
    /// <para>应发送给 Boot ROM 的模长应答。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The challenge length is outside the protocol bounds or odd.
    /// <para>挑战长度超出协议边界或为奇数。</para></exception>
    /// <exception cref="InvalidOperationException">The computed signature exceeds the modulus length.
    /// <para>算出的签名超出模数长度。</para></exception>
    public byte[] SignChallenge(ReadOnlySpan<byte> challenge)
    {
        if (challenge.Length is < 16 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(challenge),
                "The Boot ROM SLA challenge must be between 16 and 4096 bytes.");
        }

        if ((challenge.Length & 1) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(challenge),
                "The Boot ROM SLA challenge must have an even length.");
        }

        var swapped = challenge.ToArray();
        var response = new byte[ResponseLength];
        try
        {
            SwapAdjacentBytes(swapped);
            var padding = Math.Max(0, ResponseLength - challenge.Length - 3);
            var encoded = new byte[padding + challenge.Length + 3];
            try
            {
                encoded[1] = 0x01;
                encoded.AsSpan(2, padding).Fill(0xFF);
                encoded[padding + 2] = 0x00;
                swapped.CopyTo(encoded.AsSpan(padding + 3));
                var plain = new BigInteger(encoded, isUnsigned: true, isBigEndian: true);
                var signed = BigInteger.ModPow(plain, PrivateExponent, Modulus);
                if (!signed.TryWriteBytes(response, out var written, isUnsigned: true, isBigEndian: true))
                {
                    throw new InvalidOperationException("The computed SLA signature exceeds the modulus length.");
                }

                if (written < ResponseLength)
                {
                    response.AsSpan(written).CopyTo(response.AsSpan(ResponseLength - written));
                    response.AsSpan(0, ResponseLength - written).Clear();
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encoded);
            }

            SwapAdjacentBytes(response);
            return response;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(swapped);
        }
    }

    private static void SwapAdjacentBytes(Span<byte> buffer)
    {
        for (var index = 0; index + 1 < buffer.Length; index += 2)
        {
            (buffer[index], buffer[index + 1]) = (buffer[index + 1], buffer[index]);
        }
    }
}