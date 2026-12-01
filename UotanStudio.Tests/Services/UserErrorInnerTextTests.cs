using UotanStudio.Services;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Verifies the raw failure projection surfaces use instead of the localized summary: the inner message comes through
/// unchanged, with no prefix, no detail label and no localized stand-in text.
/// <para>验证界面使用原始失败文本而不是本地化摘要：内部消息原样透出，不带前缀、不带细节标签，也不替换成本地化
/// 归类文案。</para>
/// </summary>
public sealed class UserErrorInnerTextTests
{
    [Fact]
    public void DescribeInner_PlainException_ReturnsMessageWithoutPrefixOrLabel()
    {
        var exception = new IOException("The device stopped responding.");

        var text = UserError.DescribeInner(exception);

        Assert.Equal("The device stopped responding.", text);
        Assert.DoesNotContain("\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeInner_WrappedException_ReturnsInnermostMessage()
    {
        var exception = new InvalidOperationException(
            "Mirroring start failed.", new IOException("Broken pipe"));

        Assert.Equal("Broken pipe", UserError.DescribeInner(exception));
    }

    [Fact]
    public void DescribeInner_NestedAggregate_UnwrapsToInnermostMessage()
    {
        var exception = new AggregateException(new AggregateException(new IOException("Disk full")));

        Assert.Equal("Disk full", UserError.DescribeInner(exception));
    }

    [Fact]
    public void DescribeInner_BlankMessage_FallsBackToTheExceptionTypeName()
    {
        Assert.Equal(nameof(InvalidOperationException), UserError.DescribeInner(new InvalidOperationException("  ")));
    }

    [Fact]
    public void DescribeInner_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => UserError.DescribeInner(null!));
    }

    [Fact]
    public void DiagnosticExcerpt_CapturesBoundedBytesAroundOffset()
    {
        var data = new byte[256];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)i;
        }

        var excerpt = DiagnosticExcerpt.Capture(data, 128);

        Assert.Equal(128, excerpt.Offset);
        Assert.Contains("offset 128 (0x80):", excerpt.Text, StringComparison.Ordinal);
        Assert.Contains("7F 80 81", excerpt.Text, StringComparison.Ordinal);
        var rendered = excerpt.Text.Split(": ")[1].Split(' ');
        Assert.True(rendered.Length <= DiagnosticBytes.MaximumBytes, $"rendered {rendered.Length} bytes");
    }

    [Fact]
    public void DiagnosticExcerpt_EmptyBuffer_RendersNothing()
    {
        Assert.Equal(string.Empty, DiagnosticExcerpt.Capture(ReadOnlySpan<byte>.Empty, 0).Text);
    }

    [Fact]
    public void DiagnosticExcerpt_OffsetOutsideBuffer_ClampsToTheEdge()
    {
        var excerpt = DiagnosticExcerpt.Capture(new byte[] { 0xAA, 0xBB }, 9999);

        Assert.Contains("offset 9999", excerpt.Text, StringComparison.Ordinal);
        Assert.Contains("AA BB", excerpt.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeAt_KeepsTheDialogLocalizedAndReturnsNoHexExcerpt()
    {
        var data = new byte[] { 0x1F, 0x8B, 0x08, 0x00, 0xAA, 0xBB };
        var exception = new InvalidDataException("The frame magic is wrong.");

        var text = UserError.DescribeAt(exception, data, 2, "UserError_InvalidData");

        Assert.DoesNotContain("The frame magic is wrong.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1F 8B", text, StringComparison.Ordinal);
        Assert.DoesNotContain("offset 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticExcerpt_MarksTheOffsetInsideTheRenderedRun()
    {
        var data = new byte[64];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(i * 2);
        }

        var excerpt = DiagnosticExcerpt.Capture(data, 20);

        Assert.Equal(20, excerpt.Offset);
        Assert.Contains("offset 20 (0x14):", excerpt.Text, StringComparison.Ordinal);
        Assert.Contains("14 16 18", excerpt.Text, StringComparison.Ordinal);
    }

}