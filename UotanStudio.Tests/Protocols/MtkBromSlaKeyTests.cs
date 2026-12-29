using System.Numerics;
using UotanStudio.Comm.Protocols.Mtk.Sla;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkBromSlaKeyTests
{
    private const string ModulusHex =
        "5fff0b70d5de3fc5bf41cb824b4bfd14820571ce57edd3e7c668cc570e718db07dcc7a6cacd0e80dadc38aa33db37816839d97980df3e577a6e0b1169d708071e17dd259cfe538dbda804a2fc07d795841f2f59dee023a9919360d0a3f4647fdf5657d9fc5944c8bfa2802336ba23afdcde8d546e8806eb532aa7f95a01d8dd1";

    private const string PrivateExponentHex =
        "4bd992e9a2230cd2abef49e4f6a7e11d7e2add24847787b320239829c560d5eab94b8304317c938e9358e94758ae60d9b13f2913dd1a749a9941facafab574d70ebbfbcc0133a4be2134cba3ce7ee18a6d3cc98d33dab06aeee512f405a3248ea316abc31a2758d4c5a7b9dfcc02c2508a492ef3760a0d4cda827cffcadd11ed";

    private const string ChallengeHex =
        "030a11181f262d343b424950575e656c737a81888f969da4abb2b9c0c7ced5dce3eaf1f8ff060d141b222930373e454c535a61686f767d848b9299a0a7aeb5bcc3cad1d8dfe6edf4fb020910171e252c333a41484f565d646b727980878e959ca3aab1b8bfc6cdd4dbe2e9f0f7fe050c131a21282f363d444b525960676e757c";

    private const string ExpectedResponseHex =
        "92249007dbf331126bbea80c9b37952b9c854bc23318ba8fd99dd7c5476ec9a492ccced59ee5df85db7e7bd9bec5a1119c92889c8685a81cb789d707c11f5e1fb8104df7e91ed6e523fa3b1dfb5937ccbf614b2e767d43714e35312b35ed1da50c814df25e7a2722972b07ef760505a31375cde2e035a7dda55f59faf862c873";

    private const string Modulus2048Hex =
        "d16403466c530ef9bb53c1e8a96a61a4e332e17dc0f55bb46d207ac305bae9354eaac2cb3077b33740d275036b822db268200de17da3db7266b27686b8970b85737050f084f8d576904e74cd6c53b31f0bb0cd60686bf67c60da0ec20f563eea715cebdbf76d1c5c10e982ab2955d833de553c9cdafd7ea2388c02823cfe7dd9ac83fa2a8eb0685abdab56a92df1a7805e8ac0bd10c0f3dcb1770a9e6bbc3418c5f84a48b7cb2316b2c8f64972f391b116a58c9395a9ce9e743569a367086d7771d39fec8ebbba3dd2b519785a76a9f589d36d637af884543fd65bac75be823c0c50aa16d58187b97223625c54c66b5a5e4dbaeab7be89a4e340a2e241b09b2f";

    private const string PrivateExponent2048Hex =
        "9976537029b4362591c5b13873f223de5525d55df52dde283e52afa67f6c9dbf1408d2fb586a624efc93426f5f3be981f80e861ddd975a1e5e662db84f5164804a3ae717605d7f15866df9ed1497c38fdd6197243163ef22f958d7b822c57317203e9a1e7d18dad01f15054facdbddb9261a1272638da661fe4f9f0714ecf00e6541cc435afb1fd75a27d34b17ad400e9474ba850dafce266799caff32a058ff71e4c2daacaf8ba709e9ca4dc87584a7ffe8aa9a0a160ed069c3970b7dae3987ded71bd0bc824356987bd74363d46682c71913c3edbdb2a911f701f23aee3f8dd98180b5a138fd5ad74743682d2d2d1bb3d92786710248f316dd8391178ea81";

    private const string ExpectedResponse2048Hex =
        "20d1de6eae699b664aca5742923ef34dd99470976d640d6d8525294643a9b9c18f6defd1217540d1eb63f1b1b4fc83da79289280f55cf3def50ab6c51c74ba60f55ceaa908d93eea83238dc093c3f1022d9aa9e3e34ad82396758a24259ae958f68944e5cca81a6230d47c2455400c087f8a5345230673a0cab04438b63730019eda2170c9959621d9d497930bac27137bebfeafad9e105ae8203052071c8bd7ab381f8ca9b03c6afd438de10e005812bef23be99f7d2cc9623a24e010ab8d89bad2aff99f7c5b25f7ccf21d27ab4dc2bdfcc8845bc987d5d68898b272cc43cc7f1f26198256b0dae5476ba801783cbfa77f6d0de18df2b49fa5c21f92271129";

    [Fact]
    public void SignChallenge_MatchesReferenceVector()
    {
        var key = CreateKey();
        var challenge = Convert.FromHexString(ChallengeHex);

        var response = key.SignChallenge(challenge);

        Assert.Equal(128, key.ResponseLength);
        Assert.Equal(ExpectedResponseHex, Convert.ToHexStringLower(response));
    }

    [Fact]
    public void SignChallenge_2048BitKeyMatchesReferenceVector()
    {
        var key = new MtkBromSlaKey(
            "Generic/ROWAN",
            ParseUnsignedHex(Modulus2048Hex),
            ParseUnsignedHex(PrivateExponent2048Hex));

        var response = key.SignChallenge(Convert.FromHexString(ChallengeHex));

        Assert.Equal(256, key.ResponseLength);
        Assert.Equal(ExpectedResponse2048Hex, Convert.ToHexStringLower(response));
    }

    [Fact]
    public void SignChallenge_RejectsOversizedOrOddChallenge()
    {
        var key = CreateKey();

        Assert.Throws<ArgumentOutOfRangeException>(() => key.SignChallenge(new byte[14]));
        Assert.Throws<ArgumentOutOfRangeException>(() => key.SignChallenge(new byte[17]));
    }

    [Fact]
    public void Catalog_FromText_ParsesKeysInOrderAndIgnoresComments()
    {
        var text = $"# vendor\tname\tmodulus_hex\tprivate_exponent_hex\n"
            + $"Generic\tIMG_AUTH_KEY.ini\t{ModulusHex}\t{PrivateExponentHex}\n";

        var catalog = MtkBromSlaKeyCatalog.FromText(text);

        var key = Assert.Single(catalog.Keys);
        Assert.Equal("Generic/IMG_AUTH_KEY.ini", key.Name);
        Assert.Equal(ExpectedResponseHex, Convert.ToHexStringLower(key.SignChallenge(Convert.FromHexString(ChallengeHex))));
    }

    [Fact]
    public void Catalog_FromText_RejectsMalformedColumns()
    {
        Assert.Throws<ArgumentException>(() => MtkBromSlaKeyCatalog.FromText("Generic\tbad\trow"));
    }

    private static MtkBromSlaKey CreateKey() => new(
        "Generic/IMG_AUTH_KEY.ini", ParseUnsignedHex(ModulusHex), ParseUnsignedHex(PrivateExponentHex));

    private static BigInteger ParseUnsignedHex(string hex) =>
        new(Convert.FromHexString((hex.Length & 1) == 0 ? hex : "0" + hex), isUnsigned: true, isBigEndian: true);
}