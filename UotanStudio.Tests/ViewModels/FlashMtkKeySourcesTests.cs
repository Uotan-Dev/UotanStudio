using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.ViewModels;

/// <summary>Verifies the flash view model resolves the key directory and authentication file into the shared SLA and DAA provider wiring.
/// <para>验证烧录视图模型将密钥目录与认证文件解析为共享的 SLA 与 DAA 提供方接线。</para></summary>
public sealed class FlashMtkKeySourcesTests
{
    [Fact]
    public void ResolveMtkStartupKeySources_KeyDirectoryOnly_UsesSameStoreForBootResourcesAndSla()
    {
        var directory = Path.Combine(Path.GetTempPath(), "uotan-mtk-key-sources-" + Guid.NewGuid().ToString("N"));

        var sources = FlashViewModel.ResolveMtkStartupKeySources(directory, null);

        Assert.NotNull(sources.DirectoryStore);
        Assert.Same(sources.DirectoryStore, sources.BootResourceProvider);
        Assert.Same(sources.DirectoryStore, sources.BromSlaProvider);
    }

    [Fact]
    public void ResolveMtkStartupKeySources_AuthenticationFileOverridesDaaButKeepsSlaDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "uotan-mtk-key-sources-" + Guid.NewGuid().ToString("N"));
        var authenticationFile = Path.Combine(directory, "auth.bin");

        var sources = FlashViewModel.ResolveMtkStartupKeySources(directory, authenticationFile);

        Assert.NotNull(sources.DirectoryStore);
        Assert.IsType<MtkFileBootResourceProvider>(sources.BootResourceProvider);
        Assert.Same(sources.DirectoryStore, sources.BromSlaProvider);
    }

    [Fact]
    public void ResolveMtkStartupKeySources_AuthenticationFileOnly_HasNoSlaProvider()
    {
        var authenticationFile = Path.Combine(Path.GetTempPath(), "uotan-mtk-auth-" + Guid.NewGuid().ToString("N") + ".bin");

        var sources = FlashViewModel.ResolveMtkStartupKeySources(null, authenticationFile);

        Assert.Null(sources.DirectoryStore);
        Assert.IsType<MtkFileBootResourceProvider>(sources.BootResourceProvider);
        Assert.Null(sources.BromSlaProvider);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(" ", " ")]
    public void ResolveMtkStartupKeySources_NoSelection_ReturnsNulls(string? keyDirectory, string? authenticationFile)
    {
        var sources = FlashViewModel.ResolveMtkStartupKeySources(keyDirectory, authenticationFile);

        Assert.Null(sources.DirectoryStore);
        Assert.Null(sources.BootResourceProvider);
        Assert.Null(sources.BromSlaProvider);
    }
}