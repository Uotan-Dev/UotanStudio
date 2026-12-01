using System.Text;
using System.Text.Json;
using UotanStudio.Mirroring;
using Xunit;

namespace UotanStudio.Tests.Mirroring;

public sealed class OhscrcpyControlChannelTests
{
    [Fact]
    public void BuildKeyChordCommand_RecentTasksChord_HoldsBothKeysInOneUinputCall()
    {
        var command = OhscrcpyControlChannel.BuildKeyChordCommand(
            OhscrcpyConstants.KeyCodeMetaLeft, OhscrcpyConstants.KeyCodeTab);

        Assert.Equal("uinput -K -d 2076 -d 2049 -u 2076 -u 2049", command);
    }

    [Fact]
    public void BuildClipboardWriteRequest_TextIncludedInHypiumCall()
    {
        var json = Encoding.UTF8.GetString(
            OhscrcpyControlChannel.BuildClipboardWriteRequest("pasteboard.setPasteData", "hi"));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("com.ohos.devicetest.hypiumApiHelper", root.GetProperty("module").GetString());
        Assert.Equal("callHypiumApi", root.GetProperty("method").GetString());
        Assert.Equal("pasteboard.setPasteData", root.GetProperty("params").GetProperty("api").GetString());
        Assert.Equal("hi", root.GetProperty("params").GetProperty("args")[0].GetString());
    }

    [Fact]
    public void BuildClipboardReadRequest_NoArgsInHypiumCall()
    {
        var json = Encoding.UTF8.GetString(
            OhscrcpyControlChannel.BuildClipboardReadRequest("pasteboard.getPasteData"));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("pasteboard.getPasteData", root.GetProperty("params").GetProperty("api").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("params").GetProperty("args").ValueKind);
        Assert.Empty(root.GetProperty("params").GetProperty("args").EnumerateArray());
    }

    [Fact]
    public void TryReadClipboardText_ResultString_ParsesText()
    {
        using var document = JsonDocument.Parse("{\"result\":\"copied text\"}");

        Assert.True(OhscrcpyControlChannel.TryReadClipboardText(document.RootElement, out var text));
        Assert.Equal("copied text", text);
    }

    [Fact]
    public void TryReadClipboardText_NoStringResult_Rejects()
    {
        using var document = JsonDocument.Parse("{\"result\":{\"code\":5}}");

        Assert.False(OhscrcpyControlChannel.TryReadClipboardText(document.RootElement, out _));
    }
}