using UotanStudio.Net.GitHub;
using UotanStudio.Net.Http;
using Xunit;

namespace UotanStudio.Tests.Net;

public sealed class HttpDownloadAtomGitMirrorTests
{
    private const string AssetRepositoryUrl = "https://github.com/uotan-dev/uotanstudio.assets/raw/main/index.json";
    private const string AssetRepositoryMirrorUrl = "https://atomgit.com/uotan-dev/uotanstudio.assets/raw/main/index.json";
    private const string RawContentUrl = "https://raw.githubusercontent.com/uotan-dev/uotanstudio.assets/main/index.json";

    [Fact]
    public void MirrorUrl_GitHubRawPathOnAtomGit_AppendsThePathAndQueryToThePrefix()
    {
        var mirror = HttpDownload.MirrorUrl(AtomGit("https://atomgit.com"), new Uri(AssetRepositoryUrl));

        Assert.Equal(AssetRepositoryMirrorUrl, mirror.ToString());
        Assert.DoesNotContain("atomgit.com//", mirror.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://atomgit.com")]
    [InlineData("https://atomgit.com/")]
    public void MirrorUrl_BaseUrlWithAnOptionalTrailingSlash_DoesNotProduceDoubleSlashes(string baseUrl)
    {
        var text = HttpDownload.MirrorUrl(AtomGit(baseUrl), new Uri(AssetRepositoryUrl)).ToString();

        Assert.Equal(AssetRepositoryMirrorUrl, text);
        Assert.DoesNotContain("atomgit.com//", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MirrorUrl_RawContentHost_KeepsTheFullAddressAfterThePrefix()
    {
        var mirror = HttpDownload.MirrorUrl(AtomGit("https://atomgit.com"), new Uri(RawContentUrl));

        Assert.Equal("https://atomgit.com/https://raw.githubusercontent.com/uotan-dev/uotanstudio.assets/main/index.json",
            mirror.ToString());
    }

    [Fact]
    public void MirrorUrl_GitHubReleaseAsset_AppendsThePathOnceWithoutRepeatingTheOrigin()
    {
        var release = new Uri("https://github.com/uotan-dev/uotanstudio.assets/releases/download/v1.2.3/assets.zip");

        var text = HttpDownload.MirrorUrl(AtomGit("https://atomgit.com"), release).ToString();

        Assert.Equal("https://atomgit.com/uotan-dev/uotanstudio.assets/releases/download/v1.2.3/assets.zip", text);
        Assert.Equal(1, CountOccurrences(text, "/uotan-dev/uotanstudio.assets/releases"));
    }

    [Fact]
    public void MirrorUrl_NonGitHubUrl_StaysUnchanged()
    {
        var other = new Uri("https://example.org/tool.tar.gz");

        Assert.Equal(other, HttpDownload.MirrorUrl(AtomGit("https://atomgit.com"), other));
    }

    [Fact]
    public void EnumerateSources_GitHubRawPath_PutsTheOriginFirstAndTheAtomGitMirrorLast()
    {
        var origin = new Uri(AssetRepositoryUrl);

        var sources = HttpDownload.EnumerateSources(origin).ToArray();

        Assert.Equal(AssetRepositoryUrl, sources[0].ToString());
        Assert.Equal(AssetRepositoryMirrorUrl, sources[^1].ToString());
        Assert.Equal(sources.Length, sources.Distinct().Count());
    }

    [Fact]
    public void EnumerateSources_RawContentHost_AppendsTheFullAddressOnTheLastMirror()
    {
        var origin = new Uri(RawContentUrl);

        var sources = HttpDownload.EnumerateSources(origin).ToArray();

        Assert.Equal(RawContentUrl, sources[0].ToString());
        Assert.Equal("https://atomgit.com/https://raw.githubusercontent.com/uotan-dev/uotanstudio.assets/main/index.json",
            sources[^1].ToString());
        Assert.Equal(sources.Length, sources.Distinct().Count());
    }

    [Fact]
    public void EnumerateSources_DisabledSite_SkipsTheSite()
    {
        GitHubMirrorSite[] sites =
        [
            new() { Name = "atomgit", BaseUrl = "https://atomgit.com", IsEnabled = true },
            new() { Name = "disabled", BaseUrl = "https://off.example", IsEnabled = false },
        ];
        var origin = new Uri(AssetRepositoryUrl);

        var sources = HttpDownload.EnumerateSources(origin, sites).ToArray();

        Assert.Equal([AssetRepositoryUrl, AssetRepositoryMirrorUrl], sources.Select(source => source.ToString()).ToArray());
    }

    private static GitHubMirrorSite AtomGit(string baseUrl) => new()
    {
        Name = "atomgit",
        BaseUrl = baseUrl,
    };

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}