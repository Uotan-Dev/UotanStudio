using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace UotanStudio.Tests.TestInfrastructure;

/// <summary>
/// Shares generated key bytes across signing fixtures while keeping each RSA instance isolated.
/// <para>签名夹具复用生成的密钥字节，每个测试使用独立的 RSA 实例。</para>
/// </summary>
public static class SigningTestKeys
{
    private static readonly ConcurrentDictionary<(int Bits, bool Alternate), Lazy<byte[]>> Keys = new();

    /// <summary>Creates an isolated signing key with an alternate key for mismatch tests.
    /// <para>创建独立的签名密钥，备用密钥用于不匹配测试。</para></summary>
    public static RSA Create(int bits = 2048, bool alternate = false)
    {
        var encoded = Keys.GetOrAdd((bits, alternate), static identity => new(() =>
        {
            using var generated = RSA.Create(identity.Bits);
            return generated.ExportPkcs8PrivateKey();
        })).Value;
        var key = RSA.Create();
        try
        {
            key.ImportPkcs8PrivateKey(encoded, out _);
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }
}