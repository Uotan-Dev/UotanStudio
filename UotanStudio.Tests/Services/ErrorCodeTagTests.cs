using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Diagnostics;
using UotanStudio.Services;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies that a BCL exception keeps its CLR type — so every existing typed <c>catch</c> still works — while an
/// attached code still drives a precise localized dialog and the English text stays in the log.
/// <para>验证 BCL 异常保持其 CLR 类型（既有的类型化 catch 仍然有效），同时附加的错误码仍驱动精确的本地化弹窗、
/// 英文文本留在日志中。</para>
/// </summary>
public sealed class ErrorCodeTagTests
{
    [Fact]
    public void Tag_KeepsTheClrType_SoTypedCatchStillMatches()
    {
        var tagged = ErrorCodeTag.Tag(new InvalidDataException("The EROFS superblock is short."), FirmwareErrorCodes.FileSystemCorrupted);

        Assert.IsType<InvalidDataException>(tagged);
        Assert.IsAssignableFrom<InvalidDataException>(tagged);
    }

    [Fact]
    public void Describe_TaggedBclException_UsesTheAttachedCode()
    {
        var exception = ErrorCodeTag.Tag(
            new InvalidDataException("The EROFS superblock is short."), FirmwareErrorCodes.FileSystemCorrupted);

        var text = UserError.Describe(exception, key => key);

        Assert.Equal("ErrorCode_fw_filesystem_corrupted", FirstLine(text));
    }

    [Fact]
    public void Describe_TaggedBclException_KeepsEnglishOutOfTheDialog()
    {
        var exception = ErrorCodeTag.Tag(
            new InvalidDataException("The EROFS superblock is short."), FirmwareErrorCodes.FileSystemCorrupted);

        var text = UserError.Describe(exception, key => key);

        Assert.DoesNotContain("The EROFS superblock is short.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_PrefersTheInnermostCode()
    {
        var inner = ErrorCodeTag.Tag(new FormatException("bad"), FirmwareErrorCodes.Truncated);
        var outer = new InvalidDataException("wrapper", inner);

        Assert.Equal(FirmwareErrorCodes.Truncated, ErrorCodeTag.Resolve(outer));
    }

    [Fact]
    public void Resolve_UntaggedException_ReturnsNull()
        => Assert.Null(ErrorCodeTag.Resolve(new InvalidDataException("plain")));

    [Fact]
    public void Read_UntaggedException_ReturnsNull()
        => Assert.Null(ErrorCodeTag.Read(new InvalidDataException("plain")));

    private static string FirstLine(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0];
}