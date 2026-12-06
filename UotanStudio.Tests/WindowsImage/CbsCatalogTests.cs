using System.Globalization;
using System.Text;
using UotanStudio.Hash.Digests;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.WindowsImage.Cbs;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class CbsCatalogTests
{
    private const string RsaOid = "1.2.840.113549.1.1.1";

    [Fact]
    public void Parse_SyntheticSignedData_ReadsStructureAndDigestEntries()
    {
        var payload = Encoding.UTF8.GetBytes("payload");
        var other = Encoding.UTF8.GetBytes("other");
        using var temp = new TempDirectory();
        var path = temp.WriteBytes("test.cat", BuildCatalog([("payload.bin", Sha256.ComputeHash(payload)), ("other.bin", Sha256.ComputeHash(other))]));

        using var stream = File.OpenRead(path);
        var catalog = CbsCatalogParser.Parse(stream);

        Assert.Equal(CbsCatalogParser.SignedDataOid, catalog.ContentTypeOid);
        Assert.Equal(CbsCatalogParser.CatalogDigestTableOid, catalog.EncapsulatedContentTypeOid);
        Assert.Equal(1, catalog.SignerInfoCount);
        Assert.Equal(2, catalog.CertificateCount);
        Assert.Equal([CbsCatalogParser.Sha256Oid], catalog.DigestAlgorithmOids.ToArray());
        Assert.Equal(2, catalog.DigestEntries.Count);
        Assert.Equal("payload.bin", catalog.DigestEntries[0].Name);
        Assert.Equal(Sha256.ComputeHash(payload), catalog.DigestEntries[0].Digest);
        Assert.NotNull(catalog.MessageDigest);
    }

    [Fact]
    public void VerifyManifest_MatchingEntries_ReturnsMatch()
    {
        var payload = Encoding.UTF8.GetBytes("payload");
        var catalog = ParseCatalog([("payload.bin", Sha256.ComputeHash(payload))]);
        var manifest = new CbsManifest
        {
            Name = "Test.Package",
            Files = [new CbsFileEntry("payload.bin", null, "System32")],
        };

        var report = CbsCatalogVerifier.VerifyManifest(catalog, manifest);

        Assert.True(report.IsMatch);
        Assert.Empty(report.MissingCatalogEntries);
        Assert.Empty(report.UnmatchedCatalogEntries);
    }

    [Fact]
    public void VerifyFiles_DeclaredDigestTampered_IsRejected()
    {
        var payload = Encoding.UTF8.GetBytes("payload");
        var tampered = Sha256.ComputeHash(payload);
        tampered[0] ^= 0xFF;
        var catalog = ParseCatalog([("payload.bin", tampered)]);

        var report = CbsCatalogVerifier.VerifyFiles(catalog, new Dictionary<string, byte[]> { ["payload.bin"] = payload });

        Assert.False(report.IsMatch);
        Assert.Equal(["payload.bin"], report.Mismatches.ToArray());
        Assert.Empty(report.MissingFiles);
    }

    [Fact]
    public void VerifyManifest_TamperedMessageDigest_Throws()
    {
        var payload = Encoding.UTF8.GetBytes("payload");
        var bytes = BuildCatalog([("payload.bin", Sha256.ComputeHash(payload))], [0x11, 0x22, 0x33]);
        var catalog = CbsCatalogParser.Parse(new MemoryStream(bytes));
        var manifest = new CbsManifest
        {
            Name = "Test.Package",
            Files = [new CbsFileEntry("payload.bin", null, null)],
        };

        Assert.Throws<InvalidDataException>(() => CbsCatalogVerifier.VerifyManifest(catalog, manifest));
    }

    [Fact]
    public void Parse_TruncatedDer_Throws()
    {
        using var stream = new MemoryStream([0x30, 0x82, 0x01]);

        Assert.Throws<InvalidDataException>(() => CbsCatalogParser.Parse(stream));
    }

    [Fact]
    public void VerifySignature_AlwaysThrowsNotSupported()
    {
        var catalog = ParseCatalog([]);

        Assert.Throws<NotSupportedException>(() => CbsCatalogVerifier.VerifySignature(catalog));
        using var temp = new TempDirectory();
        using var payload = new MemoryStream([1, 2, 3]);
        Assert.Throws<NotSupportedException>(() => CbsSourceVerification.VerifyCatalog(Path.Combine(temp.Path, "test.cat"), payload));
    }

    [Fact]
    public void DescribeBoundaries_ReportsUnsupportedTrustAndDatabase()
    {
        var boundaries = CbsSourceVerification.DescribeBoundaries();

        Assert.Contains(boundaries, item => item.Contains("Authenticode", StringComparison.Ordinal));
        Assert.Contains(boundaries, item => item.Contains("CBS registry database", StringComparison.Ordinal));
    }

    [Fact]
    public void PackageState_NewerInstalledVersion_IsSupersededAndFiltered()
    {
        var installed = new Dictionary<string, CbsInstalledPackage>(StringComparer.OrdinalIgnoreCase)
        {
            ["Base"] = new("Base", "3.0.0.0", "amd64", "neutral"),
        };
        var baseManifest = new CbsManifest { Name = "Base", Version = "2.0.0.0", Architecture = "amd64", Language = "neutral" };
        var consumer = new CbsManifest
        {
            Name = "Consumer",
            Version = "1.0.0.0",
            Architecture = "amd64",
            Language = "neutral",
            Dependencies = [new CbsPackageDependency("Base", "4.0.0.0", "amd64", "neutral")],
        };

        var decision = CbsApplicability.Evaluate(baseManifest, installed, [baseManifest, consumer], "amd64", "en-US");
        var plan = CbsApplicability.BuildPlan([baseManifest, consumer], installed, "amd64", "en-US");

        Assert.Equal(CbsApplicabilityReason.SupersededVersion, decision.Reason);
        Assert.Empty(plan);
        Assert.Equal(1, CbsIdentityComparison.CompareVersion("10.0.22621.2", "10.0.22621.1"));
        Assert.False(CbsIdentityComparison.IsLanguageCompatible("en-US", "de-DE"));
    }

    [Fact]
    public void PackageStateStore_RoundTrip_PreservesIdentityFields()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "state.bin");
        CbsPackageStateStore.Save(path, [new CbsInstalledPackage("Pkg", "1.2.3.4", "arm64", "zh-CN")]);

        var loaded = CbsPackageStateStore.Load(path);

        Assert.Equal("1.2.3.4", loaded["Pkg"].Version);
        Assert.Equal("arm64", loaded["Pkg"].Architecture);
        Assert.Equal("zh-CN", loaded["Pkg"].Language);
    }

    private static CbsCatalog ParseCatalog(IReadOnlyList<(string Name, byte[] Digest)> entries)
    {
        return CbsCatalogParser.Parse(new MemoryStream(BuildCatalog(entries)));
    }

    private static byte[] BuildCatalog(
        IReadOnlyList<(string Name, byte[] Digest)> entries,
        byte[]? messageDigestOverride = null,
        int certificateCount = 2)
    {
        var table = Sequence(entries.Select(entry => Sequence(Utf8(entry.Name), Octet(entry.Digest))).ToArray());
        var tableDigest = messageDigestOverride ?? Sha256.ComputeHash(table);
        var signedAttributes = Explicit(
            0xA0,
            Sequence(Oid("1.2.840.113549.1.9.3"), Set(Oid(CbsCatalogParser.CatalogDigestTableOid))),
            Sequence(Oid(CbsCatalogParser.MessageDigestOid), Set(Octet(tableDigest))));
        var signer = Sequence(
            Integer(1),
            Sequence(),
            AlgorithmIdentifier(CbsCatalogParser.Sha256Oid),
            signedAttributes,
            AlgorithmIdentifier(RsaOid),
            Octet([0xAA, 0xBB]));
        var signedDataParts = new List<byte[]>
        {
            Integer(1),
            Set(AlgorithmIdentifier(CbsCatalogParser.Sha256Oid)),
            Sequence(Oid(CbsCatalogParser.CatalogDigestTableOid), Explicit(0xA0, Octet(table))),
        };
        if (certificateCount > 0)
        {
            signedDataParts.Add(Explicit(0xA0, Enumerable.Range(0, certificateCount).Select(_ => Sequence(Octet([0x01]))).ToArray()));
        }

        signedDataParts.Add(Set(signer));
        return Sequence(Oid(CbsCatalogParser.SignedDataOid), Explicit(0xA0, Sequence(signedDataParts.ToArray())));
    }

    private static byte[] AlgorithmIdentifier(string oid) => Sequence(Oid(oid), Der(0x05, []));

    private static byte[] Der(byte tag, params byte[][] values)
    {
        var payload = values.SelectMany(value => value).ToArray();
        var length = EncodeLength(payload.Length);
        var result = new byte[1 + length.Length + payload.Length];
        result[0] = tag;
        length.CopyTo(result, 1);
        payload.CopyTo(result, 1 + length.Length);
        return result;
    }

    private static byte[] Sequence(params byte[][] values) => Der(0x30, values);

    private static byte[] Set(params byte[][] values) => Der(0x31, values);

    private static byte[] Explicit(byte tag, params byte[][] values) => Der(tag, values);

    private static byte[] Octet(byte[] value) => Der(0x04, value);

    private static byte[] Utf8(string value) => Der(0x0C, Encoding.UTF8.GetBytes(value));

    private static byte[] Integer(int value)
    {
        if (value is < 0 or > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        return Der(0x02, [(byte)value]);
    }

    private static byte[] Oid(string dotted)
    {
        var arcs = dotted.Split('.').Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        var body = new List<byte> { (byte)((arcs[0] * 40) + arcs[1]) };
        for (var i = 2; i < arcs.Length; i++)
        {
            body.AddRange(EncodeBase128(arcs[i]));
        }

        return Der(0x06, body.ToArray());
    }

    private static byte[] EncodeBase128(int value)
    {
        var bytes = new List<byte>();
        var current = value;
        do
        {
            bytes.Insert(0, (byte)(current & 0x7F));
            current >>= 7;
        }
        while (current > 0);
        for (var i = 0; i < bytes.Count - 1; i++)
        {
            bytes[i] |= 0x80;
        }

        return bytes.ToArray();
    }

    private static byte[] EncodeLength(int length)
    {
        if (length < 128)
        {
            return [(byte)length];
        }

        var bytes = new List<byte>();
        var current = length;
        while (current > 0)
        {
            bytes.Insert(0, (byte)(current & 0xFF));
            current >>= 8;
        }

        return [(byte)(0x80 | bytes.Count), .. bytes];
    }
}