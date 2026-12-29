using System.Buffers.Binary;
using System.Runtime.InteropServices;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Comm.Protocols.Mtk.Sla;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Usb;
using UotanStudio.Hash.Sums;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    internal async Task InitializeLegacyIoTAsync(IReadOnlyList<MtkIoTStage> stages, bool confirmed,
        CancellationToken cancellationToken, IMtkBromSlaProvider? bromSlaProvider = null)
    {
        RequireDaMemoryWriteConfirmation(confirmed, "Legacy IoT");
        ArgumentNullException.ThrowIfNull(stages);
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.Bootloader);
            var code = RequireQueriedIdentity().HardwareCode;
            if (!MtkChipCatalog.SupportsLegacyIoT(code))
            {
                throw new NotSupportedException($"No Legacy IoT boot profile exists for 0x{code:X4}.");
            }

            var dualAgent = code == 0x6261;
            if (stages.Count != (dualAgent ? 3 : 4)
                || stages.Any(s => s.Data.Length is 0 or > MaximumAgentLength || s.SignatureLength >= s.Data.Length)
                || stages[2].SignatureLength != 0)
            {
                throw new ArgumentException("Invalid Legacy IoT loader regions.", nameof(stages));
            }
            var first = stages[dualAgent ? 0 : 1];
            var second = dualAgent ? stages[1] : null;
            var configuration = stages[2].Data;
            var stride = dualAgent ? 0x24 : stages[3].Data.Length;
            if (dualAgent ? configuration.Length < 0x1D4
                : stages[0].SignatureLength != 0 || stages[3].SignatureLength != 0
                    || stride is < 23 or > 255 || configuration.Length % stride != 0)
            {
                throw new ArgumentException("Invalid Legacy IoT configuration table.", nameof(stages));
            }

            using var da1 = OpenIoTAgent(first.Data);
            using var da2 = second is null ? null : OpenIoTAgent(second.Data);
            var firstLength = ValidateAgentUpload(da1, first.LoadAddress, first.Data.Length, (int)first.SignatureLength);
            var secondLength = second is null ? 0
                : ValidateAgentUpload(da2!, second.LoadAddress, second.Data.Length, (int)second.SignatureLength);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!dualAgent)
                {
                    await PrepareIoTEnvironmentAsync(stages[0], cancellationToken).ConfigureAwait(false);
                }
                await UploadDownloadAgentOwnedAsync(da1, first.LoadAddress, first.Data.Length, (int)first.SignatureLength,
                    null, bromSlaProvider, cancellationToken, firstLength).ConfigureAwait(false);
                if (second is not null)
                {
                    await UploadDownloadAgentOwnedAsync(da2!, second.LoadAddress, second.Data.Length, (int)second.SignatureLength,
                        null, bromSlaProvider, cancellationToken, secondLength).ConfigureAwait(false);
                    _agentAddress = first.LoadAddress;
                }
                await StartDownloadAgentOwnedAsync(true, cancellationToken).ConfigureAwait(false);
                await RequireLegacyByteAsync(0xC0, "IoT agent sync", cancellationToken).ConfigureAwait(false);
                var inventory = dualAgent
                    ? await ConfigureMt6261Async(configuration, cancellationToken).ConfigureAwait(false)
                    : await ConfigureMt2523FamilyAsync(code, configuration, stride, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                LegacyIoTStorage = inventory;
                _state = MtkSessionState.LegacyIoTStorageReady;
            }
            catch
            {
                FaultLegacyIoT();
                throw;
            }
        }
        finally
        {
            _operation.Release();
        }
    }

    private static MemoryStream OpenIoTAgent(ReadOnlyMemory<byte> data) =>
        MemoryMarshal.TryGetArray(data, out var segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(data.ToArray(), writable: false);

    private void FaultLegacyIoT()
    {
        LegacyIoTStorage = null;
        FaultLegacy();
    }

    private async Task PrepareIoTEnvironmentAsync(MtkIoTStage environment, CancellationToken token)
    {
        if (Transport is not ICommTransportZeroLengthWrite packets)
        {
            throw new NotSupportedException("Legacy IoT environment upload requires zero-length packet support.");
        }
        var length = (environment.Data.Length + 1) & ~1;
        RequireDaMemoryWindow(environment.LoadAddress, length);
        await EchoAsync([0xD9], token).ConfigureAwait(false);
        await EchoUInt32Async(environment.LoadAddress, token).ConfigureAwait(false);
        await EchoUInt32Async((uint)length, token).ConfigureAwait(false);
        await EchoUInt32Async(0x0400A000, token).ConfigureAwait(false);
        await EchoUInt32Async(0x1000, token).ConfigureAwait(false);
        var status = BinaryPrimitives.ReadUInt16BigEndian(await ReadAsync(2, _timeoutMs, token).ConfigureAwait(false));
        if (status != 0)
        {
            throw new MtkProtocolException("The target refused Legacy IoT environment preparation.", status);
        }

        var buffer = new byte[BootAgentDownloadChunkLength];
        ushort checksum = 0;
        for (var offset = 0; offset < length; offset += buffer.Length)
        {
            var chunk = environment.Data.Slice(offset, Math.Min(buffer.Length, environment.Data.Length - offset));
            chunk.Span.CopyTo(buffer);
            var count = Math.Min(buffer.Length, length - offset);
            if (chunk.Length != count)
            {
                buffer[count - 1] = 0;
            }
            checksum = WordXor16LittleEndian.Compute(buffer.AsSpan(0, count), checksum);
            await WriteAsync(buffer, count, _timeoutMs, token).ConfigureAwait(false);
            if ((offset + count) % 0x2000 == 0)
            {
                await packets.WriteZeroLengthPacketAsync(_timeoutMs, token).ConfigureAwait(false);
            }
        }
        await packets.WriteZeroLengthPacketAsync(_timeoutMs, token).ConfigureAwait(false);
        await Task.Delay(UploadSettleDelayMs, token).ConfigureAwait(false);
        var completion = await ReadAsync(4, _timeoutMs, token).ConfigureAwait(false);
        CheckStatus(BinaryPrimitives.ReadUInt16BigEndian(completion.AsSpan(2)), "IoT environment upload");
        var reported = BinaryPrimitives.ReadUInt16BigEndian(completion);
        if (reported != 0 && reported != checksum)
        {
            throw new MtkProtocolException("The Legacy IoT environment checksum does not match.", reported);
        }

        _ = await ReadAsync(6, _timeoutMs, token).ConfigureAwait(false);
        await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
        _ = await ReadAsync(2, _timeoutMs, token).ConfigureAwait(false);
        await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
        foreach (var selector in new byte[] { 0, 0x69 })
        {
            await WriteAsync([selector], _timeoutMs, token).ConfigureAwait(false);
            for (var field = 0; field < 2; field++)
            {
                _ = await ReadAsync(2, _timeoutMs, token).ConfigureAwait(false);
                await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
            }
        }
        _ = await ReadAsync(6, _timeoutMs, token).ConfigureAwait(false);
        await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
        _ = await ReadAsync(6, _timeoutMs, token).ConfigureAwait(false);
    }

    private async Task<MtkLegacyIoTStorageInfo> ConfigureMt2523FamilyAsync(ushort code, ReadOnlyMemory<byte> database,
        int stride, CancellationToken token)
    {
        byte[] request = [0x3F, 0xF3, 0xC0, 0x0C, 0, 1];
        byte[] reply = [0x0C, 0x3F, 0xF3, 0x5A, 0x69, 0x69];
        for (var i = 0; i < request.Length; i++)
        {
            await WriteAsync([request[i]], _timeoutMs, token).ConfigureAwait(false);
            await RequireLegacyByteAsync(reply[i], "IoT configuration handshake", token).ConfigureAwait(false);
        }
        await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
        var id = await ReadAsync(6, _timeoutMs, token).ConfigureAwait(false);
        var match = -1;
        for (var offset = 0; offset < database.Length; offset += stride)
        {
            token.ThrowIfCancellationRequested();
            if (database.Span.Slice(offset + 0x11, id.Length).SequenceEqual(id))
            {
                if (match >= 0)
                {
                    throw new MtkProtocolException("The Legacy IoT flash identifier matches multiple configuration records.");
                }
                match = offset;
            }
        }
        if (match < 0)
        {
            throw new MtkProtocolException("The Legacy IoT flash identifier is absent from the loader database.");
        }
        await WriteAsync([(byte)stride], _timeoutMs, token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0x5A, "IoT record size", token).ConfigureAwait(false);
        await WriteAsync(database.Slice(match, stride).ToArray(), _timeoutMs, token).ConfigureAwait(false);
        await RequireIoTSuccessAsync("flash configuration", token).ConfigureAwait(false);
        var nor = await ReadAsync(62, _timeoutMs, token).ConfigureAwait(false);
        var storage = DecodeIoTNor(code, nor, 4, 8) with { BaseAddress = BinaryPrimitives.ReadUInt32BigEndian(nor) };
        await RequireLegacyByteAsync(0x5A, "IoT flash inventory", token).ConfigureAwait(false);
        await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
        if (code == 0x2625)
        {
            await WriteAsync([0x80], _timeoutMs, token).ConfigureAwait(false);
            await RequireLegacyByteAsync(0x5A, "IoT NVDM query", token).ConfigureAwait(false);
            var packets = (ICommTransportZeroLengthWrite)Transport;
            for (var field = 0; field < 2; field++)
            {
                await packets.WriteZeroLengthPacketAsync(_timeoutMs, token).ConfigureAwait(false);
                _ = await ReadLegacyWordAsync(token).ConfigureAwait(false);
            }
        }
        return storage;
    }

    private async Task<MtkLegacyIoTStorageInfo> ConfigureMt6261Async(ReadOnlyMemory<byte> table, CancellationToken token)
    {
        _ = await ReadAsync(3, _timeoutMs, token).ConfigureAwait(false);
        byte[] setup = [0xA5, 5, 0xFE, 0, 8, 0, 0x70, 7, 0xFF, 0xFF, 2, 0, 0, 1, 3];
        await WriteAsync(setup, _timeoutMs, token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0x5A, "IoT memory setup", token).ConfigureAwait(false);

        const int recordLength = 0x24;
        for (var offset = 0; ; offset += recordLength)
        {
            var count = Math.Min(recordLength, table.Length - offset);
            await WriteAsync(table.Slice(offset, count).ToArray(), _timeoutMs, token).ConfigureAwait(false);
            var marker = (await ReadAsync(1, _timeoutMs, token).ConfigureAwait(false))[0];
            if (marker == 0x5A)
            {
                break;
            }
            if (marker != 0x69 || offset + count == table.Length)
            {
                throw new MtkProtocolException("The MT6261 configuration did not complete within DA3.", marker);
            }
        }
        await RequireLegacyByteAsync(0xA5, "IoT setup completion", token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0x69, "IoT BMT request", token).ConfigureAwait(false);
        await WriteAsync(new byte[4], _timeoutMs, token).ConfigureAwait(false);
        if (await ReadLegacyWordAsync(token).ConfigureAwait(false) == 0)
        {
            throw new MtkProtocolException("MT6261 did not return its inventory marker.");
        }

        var nor = await ReadAsync(54, _timeoutMs, token).ConfigureAwait(false);
        var nand = await ReadAsync(35, _timeoutMs, token).ConfigureAwait(false);
        var emmc = await ReadAsync(44, _timeoutMs, token).ConfigureAwait(false);
        _ = await ReadAsync(30 + 24, _timeoutMs, token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0x5A, "IoT inventory", token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0x5A, "IoT download", token).ConfigureAwait(false);
        await RequireIoTSuccessAsync("download", token).ConfigureAwait(false);
        _ = await ReadLegacyWordAsync(token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0xC1, "IoT SoC ready", token).ConfigureAwait(false);
        if (BinaryPrimitives.ReadUInt32BigEndian(nor) != 0
            || (BinaryPrimitives.ReadUInt32BigEndian(nand) == 0 && BinaryPrimitives.ReadUInt32BigEndian(nand.AsSpan(7)) != 0)
            || (BinaryPrimitives.ReadUInt32BigEndian(emmc) == 0 && BinaryPrimitives.ReadUInt32BigEndian(emmc.AsSpan(40)) != 0))
        {
            throw new MtkProtocolException("The MT6261 inventory does not identify an unambiguous NOR device.");
        }
        var storage = DecodeIoTNor(0x6261, nor, 8, 6);
        await QueryIoTFatAsync(0xA5, token).ConfigureAwait(false);
        await QueryIoTFatAsync(0x5A, token).ConfigureAwait(false);
        await SetIoTSpeedAsync(token).ConfigureAwait(false);
        return storage;
    }

    private static MtkLegacyIoTStorageInfo DecodeIoTNor(ushort code, ReadOnlySpan<byte> nor, int capacityOffset, int idOffset)
    {
        var capacity = BinaryPrimitives.ReadUInt32BigEndian(nor[capacityOffset..]);
        if (capacity == 0)
        {
            throw new MtkProtocolException("The Legacy IoT NOR inventory reports zero capacity.");
        }
        return new(code, capacity, BinaryPrimitives.ReadUInt16BigEndian(nor[idOffset..]));
    }

    private async Task RequireIoTSuccessAsync(string operation, CancellationToken token)
    {
        var status = await ReadLegacyWordAsync(token).ConfigureAwait(false);
        if (status != 0)
        {
            throw new MtkProtocolException($"Legacy IoT {operation} failed with status 0x{status:X8}.", status);
        }
    }

    private async Task QueryIoTFatAsync(byte marker, CancellationToken token)
    {
        await WriteAsync([0x59], _timeoutMs, token).ConfigureAwait(false);
        await RequireLegacyByteAsync(marker, "IoT flash selector", token).ConfigureAwait(false);
        await WriteAsync([0xF0], _timeoutMs, token).ConfigureAwait(false);
        await RequireIoTSuccessAsync("FAT query", token).ConfigureAwait(false);
        _ = await ReadAsync(24, _timeoutMs, token).ConfigureAwait(false);
    }

    private async Task SetIoTSpeedAsync(CancellationToken token)
    {
        const int baudRate = 921600;
        await WriteAsync([MtkLegacyBaudRate.SpeedCommand, MtkLegacyBaudRate.FromBaudrate(baudRate), 1],
            _timeoutMs, token).ConfigureAwait(false);
        await RequireLegacyByteAsync(0x5A, "IoT speed change", token).ConfigureAwait(false);
        await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
        if (Transport is ICommTransportBaudRateControl serial)
        {
            serial.SetBaudRate(baudRate);
        }
        else if (Transport.TryGetUsbSession(out var usb))
        {
            var controls = usb.DeviceInfo.Interfaces.Where(i => i.Class == 2).Take(2).ToArray();
            if (controls.Length == 1)
            {
                usb.SetLineCoding(controls[0].InterfaceNumber, baudRate, 0, 0, 8, _timeoutMs);
            }
        }
        await Task.Delay(100, token).ConfigureAwait(false);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await WriteAsync([0xC0], _timeoutMs, token).ConfigureAwait(false);
            if ((await ReadAsync(1, _timeoutMs, token).ConfigureAwait(false))[0] != 0xC0)
            {
                continue;
            }
            await WriteAsync(Acknowledge, _timeoutMs, token).ConfigureAwait(false);
            await RequireLegacyByteAsync(0x5A, "IoT loopback", token).ConfigureAwait(false);
            for (var value = 0; value < 256; value++)
            {
                await EchoAsync([(byte)value], token).ConfigureAwait(false);
            }
            return;
        }
        throw new MtkProtocolException("The MT6261 agent could not synchronize after the speed change.");
    }
}