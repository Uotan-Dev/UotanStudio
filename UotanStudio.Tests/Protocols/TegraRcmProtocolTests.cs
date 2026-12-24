using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class TegraRcmProtocolTests
{
    [Theory]
    [InlineData(TegraChip.Tegra20, 0x20, 0x74, 0x01, 0x0001_0000u)]
    [InlineData(TegraChip.Tegra30, 0x30, 0x74, 0x01, 0x0001_0000u)]
    [InlineData(TegraChip.Tegra114, 0x35, 0x274, 0x35, 0x0035_0001u)]
    [InlineData(TegraChip.Tegra124, 0x40, 0x284, 0x40, 0x0040_0001u)]
    public void HeaderLayout_EachGeneration_UsesTheDocumentedHeaderLength(TegraChip chip, int deviceId,
        int headerLength, uint rcmVersionMajor, uint expectedPackedVersion)
    {
        var layout = TegraRcmHeaderLayout.For(chip);

        Assert.Equal(headerLength, layout.HeaderLength);
        Assert.Equal(expectedPackedVersion, layout.RcmVersion);
        Assert.Equal(rcmVersionMajor, TegraConstants.GetRcmVersionMajor(layout.RcmVersion));
        Assert.Equal(deviceId, TegraConstants.ProductIdMask & chip switch
        {
            TegraChip.Tegra20 => TegraConstants.Tegra20ProductId,
            TegraChip.Tegra30 => TegraConstants.Tegra30ProductId,
            TegraChip.Tegra114 => TegraConstants.Tegra114ProductId,
            TegraChip.Tegra124 => TegraConstants.Tegra124ProductId,
            _ => 0
        });
    }

    [Theory]
    [InlineData(TegraChip.Tegra114)]
    [InlineData(TegraChip.Tegra124)]
    public void CreateFrame_EmittedHeader_CarriesOpcodePayloadAndVersionAtTheirDocumentedOffsets(TegraChip chip)
    {
        var layout = TegraRcmHeaderLayout.For(chip);
        var payload = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };

        var frame = TegraRcmProtocol.CreateFrame(chip, TegraRcmOpcode.DownloadMiniloader, default, payload);

        Assert.Equal(TegraRcmProtocol.GetFrameLength(chip, payload.Length), frame.Length);
        Assert.Equal((uint)frame.Length, BinaryPrimitives.ReadUInt32LittleEndian(frame));
        Assert.Equal((uint)TegraRcmOpcode.DownloadMiniloader,
            BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(layout.OpcodeOffset)));
        Assert.Equal((uint)payload.Length,
            BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(layout.PayloadLengthOffset)));
        Assert.Equal(layout.RcmVersion,
            BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(layout.RcmVersionOffset)));
        Assert.Equal(payload, frame.AsSpan(layout.HeaderLength, payload.Length).ToArray());
    }

    [Fact]
    public void CreateFrame_ShortMessage_IsPaddedToTheMinimumMessageLength()
    {
        var frame = TegraRcmProtocol.CreateFrame(TegraChip.Tegra114, TegraRcmOpcode.QueryRcmVersion);

        Assert.True(frame.Length >= TegraConstants.RcmMinimumMessageLength,
            $"An RCM frame is at least {TegraConstants.RcmMinimumMessageLength} bytes, but {frame.Length} were built.");
        var headerLength = TegraRcmHeaderLayout.For(TegraChip.Tegra114).HeaderLength;
        var paddingLength = frame.Length - headerLength;
        Assert.Equal(0, paddingLength % 16);
    }

    [Fact]
    public void CreateFrame_LongerPayload_IsPaddedToAWholeSixteenByteBlock()
    {
        var payload = new byte[TegraConstants.RcmMinimumMessageLength + 7];

        var frame = TegraRcmProtocol.CreateFrame(TegraChip.Tegra114, TegraRcmOpcode.DownloadMiniloader,
            default, payload);

        var headerLength = TegraRcmHeaderLayout.For(TegraChip.Tegra114).HeaderLength;
        Assert.Equal(0, (frame.Length - headerLength) % 16);
        var paddingLength = frame.Length - headerLength - payload.Length;
        Assert.InRange(paddingLength, 1, 16);
        Assert.Equal(0, (payload.Length + paddingLength) % 16);
    }

    [Fact]
    public void TryGetFrameLength_HeaderPrefix_ReportsTheDeclaredLength()
    {
        var frame = TegraRcmProtocol.CreateFrame(TegraChip.Tegra114, TegraRcmOpcode.Sync);

        Assert.True(TegraRcmProtocol.TryGetFrameLength(frame.AsSpan(0, 4), out var frameLength));
        Assert.Equal(frame.Length, frameLength);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0xFFFF_FFFFu)]
    public void TryGetFrameLength_ImpossibleDeclaredLength_IsRejected(uint declared)
    {
        var prefix = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(prefix, declared);

        Assert.False(TegraRcmProtocol.TryGetFrameLength(prefix, out _));
    }

    [Fact]
    public void CreateFrame_UnknownChip_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TegraRcmProtocol.CreateFrame(TegraChip.Unknown, TegraRcmOpcode.Sync));
    }

    [Theory]
    [InlineData("35.1.2.0.0", TegraChip.Tegra114)]
    [InlineData("40.1.2.0.0", TegraChip.Tegra124)]
    [InlineData("30.1.0.0.0", TegraChip.Tegra30)]
    [InlineData("20.1.0.0.0", TegraChip.Tegra20)]
    [InlineData("0x35.1.2.0.0", TegraChip.Tegra114)]
    [InlineData("99.0.0.0.0", TegraChip.Unknown)]
    [InlineData("", TegraChip.Unknown)]
    public void FromTegraId_KernelCommandLineValue_MapsToTheGeneration(string tegraId, TegraChip expected)
    {
        Assert.Equal(expected, TegraChips.FromTegraId(tegraId));
    }

    [Theory]
    [InlineData(0x7135, TegraChip.Tegra114)]
    [InlineData(0x7140, TegraChip.Tegra124)]
    [InlineData(0x7330, TegraChip.Tegra30)]
    [InlineData(0x7820, TegraChip.Tegra20)]
    public void TryMapProductId_RcmPortProductId_MapsToTheGeneration(ushort productId, TegraChip expected)
    {
        Assert.True(TegraConstants.TryMapProductId(productId, out var chip));
        Assert.Equal(expected, chip);
    }

    [Theory]
    [InlineData(0xD00D)]
    [InlineData(0x7011)]
    [InlineData(0x0000)]
    public void TryMapProductId_NonRcmProductId_IsRejected(ushort productId)
    {
        Assert.False(TegraConstants.TryMapProductId(productId, out _));
    }

    [Fact]
    public void IsTegraRcmEndpoint_PiscesFastbootPair_IsNotAnRcmEndpoint()
    {
        Assert.False(TegraConstants.IsTegraRcmEndpoint(0x18D1, 0xD00D));
    }

    [Fact]
    public void IsTegraRcmEndpoint_Tegra4Port_IsAnRcmEndpoint()
    {
        Assert.True(TegraConstants.IsTegraRcmEndpoint(TegraConstants.NvidiaVendorId, 0x7135));
    }

    [Fact]
    public void IsTegraRcmEndpoint_NvidiaVendorWithNonRcmProduct_IsRejected()
    {
        Assert.False(TegraConstants.IsTegraRcmEndpoint(TegraConstants.NvidiaVendorId, 0xD00D));
    }

    [Fact]
    public async Task QueryVersionMethods_VendorVersionWords_AreReturnedInsteadOfTreatedAsErrors()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(UInt32(0x0035_0001u));
        transport.Enqueue(UInt32(0x0102_0304u));
        transport.Enqueue(UInt32(0x0506_0708u));
        using var session = new TegraRcmSession(transport);

        var rcmVersion = await session.QueryRcmVersionAsync(TegraChip.Tegra114, cancellationToken);
        var brVersion = await session.QueryBrVersionAsync(TegraChip.Tegra114, cancellationToken);
        var bdVersion = await session.QueryBdVersionAsync(TegraChip.Tegra114, cancellationToken);

        Assert.Equal(0x0035_0001u, rcmVersion);
        Assert.Equal(0x0102_0304u, brVersion);
        Assert.Equal(0x0506_0708u, bdVersion);
        Assert.Equal(3, transport.Writes.Count);
        Assert.Equal(3, transport.ReadCount);
        var layout = TegraRcmHeaderLayout.For(TegraChip.Tegra114);
        Assert.Equal((uint)TegraRcmOpcode.QueryRcmVersion,
            BinaryPrimitives.ReadUInt32LittleEndian(transport.Writes[0].AsSpan(layout.OpcodeOffset)));
        Assert.Equal((uint)TegraRcmOpcode.QueryBootRomVersion,
            BinaryPrimitives.ReadUInt32LittleEndian(transport.Writes[1].AsSpan(layout.OpcodeOffset)));
        Assert.Equal((uint)TegraRcmOpcode.QueryBootDeviceVersion,
            BinaryPrimitives.ReadUInt32LittleEndian(transport.Writes[2].AsSpan(layout.OpcodeOffset)));
    }

    [Fact]
    public async Task DownloadMiniloader_LargeImage_WritesOneFrameCarryingEntryArgsAndPayload()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(UInt32(0));
        var image = new byte[0x4000 + 13];
        for (var index = 0; index < image.Length; index++)
        {
            image[index] = (byte)(index * 7);
        }

        using var session = new TegraRcmSession(transport);
        await session.DownloadMiniloaderAsync(image, TegraChip.Tegra114, 0x4000_e000u, null, cancellationToken);

        var frame = Assert.Single(transport.Writes);
        var layout = TegraRcmHeaderLayout.For(TegraChip.Tegra114);
        Assert.Equal(TegraRcmProtocol.GetFrameLength(TegraChip.Tegra114, image.Length), frame.Length);
        Assert.Equal((uint)frame.Length, BinaryPrimitives.ReadUInt32LittleEndian(frame));
        Assert.Equal((uint)TegraRcmOpcode.DownloadMiniloader,
            BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(layout.OpcodeOffset)));
        Assert.Equal((uint)image.Length,
            BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(layout.PayloadLengthOffset)));
        Assert.Equal(0x4000_e000u, BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(layout.ArgsOffset)));
        Assert.All(frame.AsSpan(layout.ArgsOffset + 4, 44).ToArray(), value => Assert.Equal(0, value));
        Assert.Equal(image, frame.AsSpan(layout.HeaderLength, image.Length).ToArray());
        Assert.Equal(1, transport.ReadCount);
    }

    [Fact]
    public async Task DownloadMiniloader_DeviceReportsNonZeroStatus_ThrowsWithReportedStatus()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        transport.Enqueue(UInt32(5));
        using var session = new TegraRcmSession(transport);

        var exception = await Assert.ThrowsAsync<TegraProtocolException>(() =>
            session.DownloadMiniloaderAsync(new byte[] { 1, 2, 3 }, TegraChip.Tegra124, 0x4000_e000u, null,
                cancellationToken));

        Assert.Equal(5u, exception.StatusCode);
    }

    [Fact]
    public async Task ReadResponseAsync_FourByteStatusWord_ReadsOnlyTheStatusWord()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var requests = new List<(int Offset, int Length)>();

        var reply = await TegraRcmProtocol.ReadResponseAsync(
            (buffer, offset, length, _, _) =>
            {
                requests.Add((offset, length));
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), 0u);
                return ValueTask.FromResult(4);
            },
            1000,
            cancellationToken);

        Assert.Equal(4, reply.Length);
        Assert.Equal(0u, reply.Value);
        var request = Assert.Single(requests);
        Assert.Equal(0, request.Offset);
        Assert.Equal(16, request.Length);
    }

    [Fact]
    public async Task ReadResponseAsync_ErrorRecord_ReadsTheRecordAndItsText()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var record = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(record, 1u);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(4), (0x1234u << 16) | 4u);
        var chunks = new Queue<byte[]>();
        chunks.Enqueue(record);
        chunks.Enqueue("fail"u8.ToArray());

        var reply = await TegraRcmProtocol.ReadResponseAsync(
            (buffer, offset, length, _, _) =>
            {
                var chunk = chunks.Dequeue();
                var count = Math.Min(chunk.Length, length);
                chunk.AsSpan(0, count).CopyTo(buffer.AsSpan(offset));
                return ValueTask.FromResult(count);
            },
            1000,
            cancellationToken);

        Assert.Equal(16, reply.Length);
        Assert.Equal((ushort)0x1234, reply.ErrorCode);
        Assert.Equal((ushort)4, reply.MessageLength);
    }

    private static byte[] UInt32(uint value)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
}