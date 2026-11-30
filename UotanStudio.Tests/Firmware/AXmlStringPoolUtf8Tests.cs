using System.Buffers.Binary;
using UotanStudio.Firmware.AndroidMeta.Arsc;
using UotanStudio.Firmware.AndroidMeta.AXml;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>Checks Android string-pool UTF-8 decoding, including CESU-8 surrogate code units from real resource tables. <para>检查 Android 字符串池的 UTF-8 解码，包括真实资源表中出现的 CESU-8 代理码元。</para></summary>
public class AXmlStringPoolUtf8Tests
{
    [Fact]
    public void Parse_Cesu8SurrogatePairs_DecodesUtf16CodeUnits()
    {
        var bytes = Convert.FromHexString("EDA0BCEDB7A8EDA0BCEDB7B3202B3836");
        var table = ArscParser.Parse(Table((8, bytes)));

        Assert.True(table.GlobalPool.IsUtf8);
        Assert.Equal("\uD83C\uDDE8\uD83C\uDDF3 +86", table.GlobalPool.GetString(0));
    }

    [Fact]
    public void Parse_FourByteUtf8_ProducesSurrogatePair()
    {
        var table = ArscParser.Parse(Table((4, Convert.FromHexString("41F09F988042"))));

        Assert.Equal("A\U0001F600B", table.GlobalPool.GetString(0));
    }

    [Fact]
    public void Parse_UnpairedSurrogateCodeUnit_PreservesIt()
    {
        var table = ArscParser.Parse(Table((1, Convert.FromHexString("EDA0BC"))));

        Assert.Equal("\uD83C", table.GlobalPool.GetString(0));
    }

    [Fact]
    public void Parse_MalformedUtf8_Throws()
        => Assert.Throws<AXmlException>(() => ArscParser.Parse(Table((2, Convert.FromHexString("C2")))));

    private static byte[] Table((int CharLen, byte[] Bytes) entry)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        writer.Write((ushort)2);
        writer.Write((ushort)12);
        writer.Write(0u);
        writer.Write(0u);
        var dataSize = 2 + entry.Bytes.Length + 1;
        while ((28 + 4 + dataSize) % 4 != 0) dataSize++;
        writer.Write((ushort)1);
        writer.Write((ushort)28);
        writer.Write((uint)(28 + 4 + dataSize));
        writer.Write(1u);
        writer.Write(0u);
        writer.Write(0x100u);
        writer.Write(32u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write((byte)entry.CharLen);
        writer.Write((byte)entry.Bytes.Length);
        writer.Write(entry.Bytes);
        writer.Write((byte)0);
        while (stream.Position % 4 != 0) writer.Write((byte)0);
        var result = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)result.Length);
        return result;
    }
}