using UotanStudio.Compress;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Diagnostics;
using UotanStudio.Services;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies that a coded failure resolves to its dedicated localized sentence instead of the generic category of its
/// CLR type, which is what lets a leaf library describe a precise cause without knowing the UI language.
/// <para>验证带错误码的失败解析为专用本地化文案，而不是其 CLR 类型的通用归类；这正是叶子库无需了解界面语言即可精确
/// 描述原因的前提。</para>
/// </summary>
public sealed class ErrorCodeLocalizationTests
{
    [Fact]
    public void Describe_CompressionException_UsesTheCodedSentence()
    {
        var exception = new CompressionException(CompressErrorCodes.MagicInvalid, "The LZ4 magic does not match.");

        var text = UserError.Describe(exception, key => key);

        Assert.Equal("ErrorCode_comp_general_magic_invalid", FirstLine(text));
    }

    [Fact]
    public void Describe_FirmwareCodedException_UsesTheCodedSentence()
    {
        var exception = new FirmwareCodedException(FirmwareErrorCodes.SignatureInvalid, "The v2 block does not verify.");

        var text = UserError.Describe(exception, key => key);

        Assert.Equal("ErrorCode_fw_apk_signature_invalid", FirstLine(text));
    }

    [Fact]
    public void Describe_UncodedException_KeepsTheGenericCategory()
    {
        var text = UserError.Describe(new InvalidDataException("Something broke."), key => key);

        Assert.Equal("UserError_InvalidData", FirstLine(text));
    }

    [Fact]
    public void Describe_CodedException_KeepsTheDialogLocalized()
    {
        var exception = new CompressionException(CompressErrorCodes.Truncated, "The frame ended early.");

        var text = UserError.Describe(exception, key => key);

        Assert.DoesNotContain("The frame ended early.", text, StringComparison.Ordinal);
        Assert.Equal("ErrorCode_comp_general_truncated", FirstLine(text));
    }

    private static string FirstLine(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0];
}

/// <summary>
/// A firmware failure used by the localization tests: it exercises the shared diagnostic contract exactly as a real
/// firmware type does. <para>供本地化测试使用的固件失败：其行为与真实固件类型完全一致。</para>
/// </summary>
internal sealed class FirmwareCodedException : DiagnosticException
{
    internal FirmwareCodedException(ErrorCode errorCode, string message) : base(errorCode, message) { }
}