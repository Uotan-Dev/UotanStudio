using System.Numerics;
using System.Security.Cryptography;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Sla;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>Verifies the user-directory key store exposes SLA private keys and DAA resources from one directory with deterministic ordering and explicit failure behaviour.
/// <para>验证用户目录密钥库从同一目录提供 SLA 私钥与 DAA 资源，并具有确定性的排序与明确的失败行为。</para></summary>
public sealed class MtkDirectoryKeyStoreTests
{
    [Fact]
    public void Keys_LoadsSlaPemFiles_OrdersByHardwareCodeAndSpecificity()
    {
        using var temp = new TempKeysDirectory();
        var expected = new Dictionary<string, (BigInteger Modulus, BigInteger PrivateExponent)>(StringComparer.Ordinal)
        {
            ["sla_0717.pem"] = WriteKey(Path.Combine(temp.Root, "sla_0717.pem")),
            ["SLA_0766_8a00.PEM"] = WriteKey(Path.Combine(temp.Root, "SLA_0766_8a00.PEM")),
            ["sla_0766.pem"] = WriteKey(Path.Combine(temp.Root, "sla_0766.pem"))
        };
        File.WriteAllText(Path.Combine(temp.Root, "sla_notes.txt"), "ignored");
        File.WriteAllText(Path.Combine(temp.Root, "sla_zzzz.pem"), "ignored");
        File.WriteAllText(Path.Combine(temp.Root, "unrelated.pem"), "ignored");
        var store = new MtkDirectoryKeyStore(temp.Root);

        var keys = store.Keys;

        Assert.Equal(new[] { "sla_0717.pem", "SLA_0766_8a00.PEM", "sla_0766.pem" }, keys.Select(key => key.Name).ToArray());
        foreach (var key in keys)
        {
            Assert.Equal(expected[key.Name].Modulus, key.Modulus);
            Assert.Equal(expected[key.Name].PrivateExponent, key.PrivateExponent);
            Assert.Equal(128, key.ResponseLength);
        }

        Assert.Same(keys, store.Keys);
        Assert.Same(keys, ((IMtkBromSlaProvider)store).Keys);
    }

    [Fact]
    public void Keys_WithMalformedPem_ThrowsInvalidDataException()
    {
        using var temp = new TempKeysDirectory();
        File.WriteAllText(Path.Combine(temp.Root, "sla_0766.pem"), "not a PEM key");
        var store = new MtkDirectoryKeyStore(temp.Root);

        var error = Assert.Throws<InvalidDataException>(() =>
        {
            _ = store.Keys;
        });

        Assert.Contains("sla_0766.pem", error.Message);
        Assert.NotNull(error.InnerException);
    }

    [Fact]
    public void Keys_WithPublicKeyPem_ThrowsInvalidDataException()
    {
        using var temp = new TempKeysDirectory();
        using var rsa = RSA.Create(1024);
        File.WriteAllText(Path.Combine(temp.Root, "sla_0766.pem"), rsa.ExportSubjectPublicKeyInfoPem());
        var store = new MtkDirectoryKeyStore(temp.Root);

        Assert.Throws<InvalidDataException>(() =>
        {
            _ = store.Keys;
        });
    }

    [Fact]
    public async Task Keys_WithMissingDirectory_IsEmpty_AndDaaResourcesAreNull()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempKeysDirectory();
        var store = new MtkDirectoryKeyStore(Path.Combine(temp.Root, "missing"));
        var device = new MtkDeviceInfo(0x0766, 0x8A00, 0xCA00, 0x0000, 0x4);

        Assert.Empty(store.Keys);
        Assert.Null(await store.ResolveRootCertificateAsync(device, token));
        Assert.Null(await store.ResolveAuthenticationAsync(device, token));
    }

    [Fact]
    public async Task DaaResources_WithSlaKeys_RemainReadable()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempKeysDirectory();
        var device = new MtkDeviceInfo(0x0766, 0x8A00, 0xCA00, 0x0000, 0x4);
        var certificate = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var authentication = new byte[] { 0x05, 0x06, 0x07, 0x08, 0x09 };
        await File.WriteAllBytesAsync(Path.Combine(temp.Root, "daa_cert_0766.bin"), certificate, token);
        await File.WriteAllBytesAsync(Path.Combine(temp.Root, "daa_auth_0766.bin"), authentication, token);
        WriteKey(Path.Combine(temp.Root, "sla_0766.pem"));
        var store = new MtkDirectoryKeyStore(temp.Root);

        var resolvedCertificate = await store.ResolveRootCertificateAsync(device, token);
        var resolvedAuthentication = await store.ResolveAuthenticationAsync(device, token);
        using var owned = await store.OpenAsync(device, MtkBootResourceKind.Authentication, token);
        using var copy = new MemoryStream();
        await owned.Stream.CopyToAsync(copy, token);

        Assert.Equal(certificate, resolvedCertificate!.Value.ToArray());
        Assert.Equal(authentication, resolvedAuthentication!.Value.ToArray());
        Assert.Equal(authentication.Length, owned.Length);
        Assert.Equal(authentication, copy.ToArray());
        Assert.Single(store.Keys);
    }

    private static (BigInteger Modulus, BigInteger PrivateExponent) WriteKey(string path)
    {
        using var rsa = RSA.Create(1024);
        var parameters = rsa.ExportParameters(includePrivateParameters: true);
        File.WriteAllText(path, rsa.ExportRSAPrivateKeyPem());
        return (new BigInteger(parameters.Modulus!, isUnsigned: true, isBigEndian: true),
            new BigInteger(parameters.D!, isUnsigned: true, isBigEndian: true));
    }

    private sealed class TempKeysDirectory : IDisposable
    {
        public TempKeysDirectory()
        {
            Root = Path.Combine(Path.GetTempPath(), "uotan-mtk-keys-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}