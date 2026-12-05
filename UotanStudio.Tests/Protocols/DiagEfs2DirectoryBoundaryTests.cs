using UotanStudio.Comm.Protocols.Diag;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// EFS2 directory replies are untrusted: a record shorter than the six-byte type+name header
/// must be rejected without throwing and without yielding an entry.
/// <para>EFS2 目录应答按不可信输入处理：短于六字节类型+名字头的记录必须被拒绝，既不抛异常也不产出条目。</para>
/// </summary>
public sealed class DiagEfs2DirectoryBoundaryTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task ListEfsDirectoryAsync_RecordSizeBelowHeader_RejectsWithoutEntries(uint recordSize)
    {
        var transport = new ScriptedDiagTransport();
        transport.EnqueueReply(BuildDirectoryReply(BuildRecord(recordSize)));
        using var session = new DiagSession(transport);

        var entries = await session.ListEfsDirectoryAsync("/nv", TestContext.Current.CancellationToken);

        Assert.Empty(entries);
    }

    [Fact]
    public async Task ListEfsDirectoryAsync_RecordSizeAtHeader_YieldsEntry()
    {
        var transport = new ScriptedDiagTransport();
        transport.EnqueueReply(BuildDirectoryReply(BuildRecord(8)));
        using var session = new DiagSession(transport);

        var entries = await session.ListEfsDirectoryAsync("/nv", TestContext.Current.CancellationToken);

        Assert.Single(entries);
        Assert.Equal("a", entries[0].Name);
        Assert.True(entries[0].IsDirectory);
    }

    private static byte[] BuildRecord(uint recordSize)
    {
        var record = new byte[recordSize];
        record[0] = (byte)recordSize;
        if (recordSize >= 6)
        {
            record[4] = 1;
            record[6] = (byte)'a';
        }

        return record;
    }

    private static byte[] BuildDirectoryReply(byte[] record)
    {
        byte[] body = [
            0, 0, 0, 0,
            0, 0, 0, 0,
            .. record
        ];
        byte[] payload = [
            DiagConstants.SubsysDispatchResponse,
            (byte)(DiagConstants.Efs2SubsystemId & 0xFF),
            (byte)(DiagConstants.Efs2SubsystemId >> 8),
            (byte)(DiagConstants.Efs2ListDirectory & 0xFF),
            (byte)(DiagConstants.Efs2ListDirectory >> 8),
            .. body
        ];
        return payload;
    }
}