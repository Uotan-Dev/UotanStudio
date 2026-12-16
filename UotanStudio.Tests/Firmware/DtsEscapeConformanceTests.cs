using UotanStudio.Firmware.Formats.DeviceTree;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// DTS string escape conformance with dtc 1.7.2: the C-style control escapes <c>\a</c>, <c>\b</c>,
/// <c>\v</c> and <c>\f</c> that dtb decompilation emits must parse back to 0x07, 0x08, 0x0B and
/// 0x0C, and a decoded blob carrying those bytes must decompile to the same escape sequences.
/// <para>DTS 字符串转义与 dtc 1.7.2 的一致性：dtb 反编译输出的 <c>\a</c>、<c>\b</c>、<c>\v</c>、<c>\f</c>
/// 必须还原为 0x07、0x08、0x0B、0x0C，且携带这些字节的数据块反编译时必须输出相同的转义序列。</para>
/// </summary>
public class DtsEscapeConformanceTests
{
    [Fact]
    public void Parse_ControlEscapesInString_RestoresExactByteValues()
    {
        var result = DtsFormat.Parse("""
            /dts-v1/;
            / { esc = "\a\b\v\f"; };
            """);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.NotNull(result.Tree);
        var property = result.Tree!.Root.FindProperty("esc");
        Assert.NotNull(property);
        Assert.Equal([0x07, 0x08, 0x0B, 0x0C, 0x00], property!.ValueBytes);
        Assert.Equal("\a\b\v\f", property.GetString());
    }

    [Fact]
    public void Write_ControlByteValue_EmitsDtcEscapeSequences()
    {
        var tree = new DeviceTree();
        tree.Root.AddProperty("esc", new byte[] { 0x07, 0x08, 0x0B, 0x0C, 0x00 });

        var written = DtsFormat.Write(tree);

        Assert.Contains("\"\\a\\b\\v\\f\"", written);
    }

    [Fact]
    public void DtbToDts_ControlByteValue_EmitsDtcEscapeSequences()
    {
        var tree = new DeviceTree();
        tree.Root.AddProperty("esc", new byte[] { 0x07, 0x08, 0x0B, 0x0C, 0x00 });

        var decompiled = DtsFormat.Write(DtbFormat.Read(DtbFormat.Write(tree)));

        Assert.Contains("\"\\a\\b\\v\\f\"", decompiled);
    }
}