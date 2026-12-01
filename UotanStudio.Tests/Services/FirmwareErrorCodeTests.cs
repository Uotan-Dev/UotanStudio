using UotanStudio.Firmware.Archive;
using UotanStudio.Firmware.FileSystem;
using UotanStudio.Services;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies the firmware exception families reach the localized dialog through their stable codes, while a bare BCL
/// exception still falls back to its generic category.
/// <para>验证固件异常家族经稳定错误码到达本地化弹窗，而裸 BCL 异常仍回退到其通用归类。</para>
/// </summary>
public sealed class FirmwareErrorCodeTests
{
    [Fact]
    public void Describe_FileSystemCorruption_UsesTheFamilyCode()
    {
        var text = UserError.Describe(new FileSystemCorruptedException("The inode table is inconsistent."), key => key);

        Assert.Equal("ErrorCode_fw_filesystem_corrupted", FirstLine(text));
    }

    [Fact]
    public void Describe_ArchiveUnsupported_UsesTheFamilyCode()
    {
        var text = UserError.Describe(new ArchiveUnsupportedFeatureException("The archive uses ZSTD."), key => key);

        Assert.Equal("ErrorCode_fw_archive_unsupported_feature", FirstLine(text));
    }

    [Fact]
    public void Describe_FileSystemCorruption_KeepsTheDialogFreeOfEnglish()
    {
        var text = UserError.Describe(new FileSystemCorruptedException("The inode table is inconsistent."), key => key);

        Assert.DoesNotContain("The inode table is inconsistent.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_BareBclException_FallsBackToTheGenericCategory()
    {
        var text = UserError.Describe(new InvalidDataException("Something broke."), key => key);

        Assert.Equal("UserError_InvalidData", FirstLine(text));
    }

    private static string FirstLine(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0];
}