using UotanStudio.WindowsImage.Cbs;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class CbsManifestParserTests
{
    [Fact]
    public void Parse_AssemblyAndFiles_ReturnsBoundedManifest()
    {
        var xml = "<package><assemblyIdentity name=\"Microsoft.Test\" version=\"1.0.0.0\" processorArchitecture=\"amd64\" language=\"neutral\"/><dependency name=\"Microsoft.Base\" version=\"1.0.0.0\" processorArchitecture=\"amd64\" language=\"neutral\"/><file name=\"test.dll\" sourceName=\"test.dll\" destinationPath=\"System32\"/></package>";
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));

        var manifest = CbsManifestParser.Parse(stream);

        Assert.Equal("Microsoft.Test", manifest.Name);
        Assert.Equal("amd64", manifest.Architecture);
        Assert.Contains("Microsoft.Test", manifest.AssemblyIdentities);
        Assert.Single(manifest.Files);
        Assert.Equal("test.dll", manifest.Files[0].Name);
        Assert.Single(manifest.Dependencies);
        Assert.Equal("Microsoft.Base", manifest.Dependencies[0].Name);
    }

    [Fact]
    public void Parse_Dtd_IsRejected()
    {
        var xml = "<!DOCTYPE package [<!ENTITY xxe SYSTEM \"file:///secret\">]><package><assemblyIdentity name=\"&xxe;\"/></package>";
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));

        Assert.ThrowsAny<Exception>(() => CbsManifestParser.Parse(stream));
    }
}
