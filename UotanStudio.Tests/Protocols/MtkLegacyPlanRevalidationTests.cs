using System.Buffers.Binary;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Firmware.Formats;
using UotanStudio.Firmware.Formats.MtkBootRom;
using UotanStudio.Firmware.Formats.PartitionTable;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkLegacyPlanRevalidationTests
{
    private const byte UserRegion = MtkLegacyEmmcRegion.User;
    private const int RegionBytes = 0x4000_0000;
    private const long PartitionOffset = 2048L * MtkMbrSnapshot.SectorSize;

    private static MtkLegacyStorageInfo CreateStorage()
    {
        var inventory = new byte[92];
        for (var index = 0; index < 7; index++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(inventory.AsSpan(4 + index * 8), 0x200_0000UL);
        }

        BinaryPrimitives.WriteUInt64BigEndian(inventory.AsSpan(60), RegionBytes);
        return MtkLegacyStorageInfo.Parse(inventory);
    }

    private static byte[] CreateMbrSector(uint firstLba = 2048, uint sectorCount = 0x1000)
    {
        var sector = new byte[MtkMbrSnapshot.SectorSize];
        var entry = sector.AsSpan(446);
        entry[4] = 0x83;
        BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], firstLba);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], sectorCount);
        sector[^2] = 0x55;
        sector[^1] = 0xAA;
        return sector;
    }

    private static MtkLegacyPartitionTableSnapshot CreateSnapshot(MtkLegacyStorageInfo storage, byte[] mbrSector) =>
        new(storage, UserRegion, 0, MtkBromLayoutHeader.None, PartitionTableKind.Mbr, null,
            new MtkMbrSnapshot(UserRegion, RegionBytes / MtkMbrSnapshot.SectorSize,
                MtkMbrSnapshot.ReadEntries(mbrSector), [], []));

    private static string CreateSourceFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "uotan-legacy-plan-" + Guid.NewGuid().ToString("N") + ".img");
        File.WriteAllBytes(path, new byte[512]);
        return path;
    }

    private static void SetSessionState(MtkSession session, MtkLegacyStorageInfo storage)
    {
        var type = typeof(MtkSession);
        type.GetField("_state", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, MtkSessionState.LegacyStorageReady);
        type.GetField("<LegacyStorage>k__BackingField",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, storage);
        type.GetField("_legacyOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(session, new MtkLegacyOptions
            {
                HostOs = MtkXmlHostOs.Windows,
                StoragePacketLength = 512,
                StartupTimeoutMs = 1000
            });
    }

    private sealed class LegacyTableDevice
    {
        private const int PacketLength = 512;
        private readonly ScriptedCommTransport _transport;
        private readonly byte[] _mbr;
        private bool _awaitingPartitionSwitch;

        internal LegacyTableDevice(ScriptedCommTransport transport, byte[] mbr)
        {
            _transport = transport;
            _mbr = mbr;
            transport.OnWrite = Respond;
        }

        internal int ReadHeaders { get; private set; }

        internal int WriteHeaders { get; private set; }

        private IEnumerable<byte[]> Respond(byte[] written)
        {
            if (written.Length == 1)
            {
                if (_awaitingPartitionSwitch)
                {
                    _awaitingPartitionSwitch = false;
                    return [[0x5A]];
                }

                return written[0] switch
                {
                    0x60 => SwitchPartition(),
                    0x72 => [[0x5A, 0x01]],
                    _ => []
                };
            }

            if (written.Length != 23)
            {
                return [];
            }

            var header = written;
            var offset = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(3));
            var requested = (int)BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(11));
            if (header[0] == 0xD6)
            {
                return RespondRead(offset, requested);
            }

            if (header[0] == 0x62)
            {
                WriteHeaders++;
                _transport.Enqueue([0x5A]);
                _transport.Enqueue([0x69]);
                return [];
            }

            return [];
        }

        private IEnumerable<byte[]> SwitchPartition()
        {
            _awaitingPartitionSwitch = true;
            return [[0x5A]];
        }

        private IEnumerable<byte[]> RespondRead(long offset, int requested)
        {
            ReadHeaders++;
            var lead = (int)(offset % MtkMbrSnapshot.SectorSize);
            var windowStart = offset - lead;
            var rounded = (requested + lead + MtkMbrSnapshot.SectorSize - 1) / MtkMbrSnapshot.SectorSize
                * MtkMbrSnapshot.SectorSize;
            var length = (int)Math.Min(rounded, RegionBytes - windowStart);
            var payload = new byte[length];
            if (windowStart == 0 && length >= _mbr.Length)
            {
                _mbr.CopyTo(payload, 0);
            }

            var stream = new List<byte> { 0x5A };
            for (var position = 0; position < length; position += PacketLength)
            {
                var count = Math.Min(PacketLength, length - position);
                var data = payload.AsSpan(position, count).ToArray();
                var checksum = new byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(checksum, Checksum(data));
                stream.AddRange(data);
                stream.AddRange(checksum);
            }

            _transport.Enqueue(stream.ToArray());
            return [];
        }

        private static ushort Checksum(ReadOnlySpan<byte> bytes)
        {
            ushort sum = 0;
            foreach (var value in bytes)
            {
                sum += value;
            }

            return sum;
        }
    }

    [Fact]
    public void Prepare_CarriesValidatedPartitionTableSnapshot()
    {
        var storage = CreateStorage();
        var snapshot = CreateSnapshot(storage, CreateMbrSector());
        var path = CreateSourceFile();
        try
        {
            using var plan = MtkLegacyFlashPlan.Prepare(snapshot,
                [new MtkLegacyPartitionFlashStep("mbr-83-1", MtkFlashStepKind.Raw, 0, 512, path)],
                TestContext.Current.CancellationToken);

            Assert.Same(snapshot, plan.PartitionTableSnapshot);
            Assert.Null(plan.GptSnapshot);
            Assert.Equal(PartitionOffset, plan.Operations[0].Offset);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExecuteLegacyPlanAsync_MetadataChanged_RejectsBeforeAnyWrite()
    {
        var storage = CreateStorage();
        var original = CreateMbrSector();
        var changed = (byte[])original.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(changed.AsSpan(446 + 12), 0x2000);
        var snapshot = CreateSnapshot(storage, original);
        var path = CreateSourceFile();
        try
        {
            var transport = new ScriptedCommTransport();
            using var session = new MtkSession(transport, timeoutMs: 1000, handshakeTimeoutMs: 100);
            SetSessionState(session, storage);
            var device = new LegacyTableDevice(transport, changed);
            using var plan = MtkLegacyFlashPlan.Prepare(snapshot,
                [new MtkLegacyPartitionFlashStep("mbr-83-1", MtkFlashStepKind.Raw, 0, 512, path)],
                TestContext.Current.CancellationToken);

            var error = await Assert.ThrowsAsync<InvalidDataException>(
                () => session.ExecuteLegacyPlanAsync(plan, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("MBR metadata changed", error.Message);
            Assert.Equal(0, device.WriteHeaders);
            Assert.Equal(MtkFlashPlanState.Failed, plan.State);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExecuteLegacyPlanAsync_UnchangedMetadata_RevalidatesThenWrites()
    {
        var storage = CreateStorage();
        var original = CreateMbrSector();
        var snapshot = CreateSnapshot(storage, original);
        var path = CreateSourceFile();
        try
        {
            var transport = new ScriptedCommTransport();
            using var session = new MtkSession(transport, timeoutMs: 1000, handshakeTimeoutMs: 100);
            SetSessionState(session, storage);
            var device = new LegacyTableDevice(transport, original);
            using var plan = MtkLegacyFlashPlan.Prepare(snapshot,
                [new MtkLegacyPartitionFlashStep("mbr-83-1", MtkFlashStepKind.Raw, 0, 512, path)],
                TestContext.Current.CancellationToken);

            var result = await session.ExecuteLegacyPlanAsync(plan, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(1, result.CompletedOperations);
            Assert.Equal(512, result.WrittenBytes);
            Assert.Equal(2, device.ReadHeaders);
            Assert.Equal(1, device.WriteHeaders);
            Assert.Equal(MtkFlashPlanState.Completed, plan.State);
        }
        finally
        {
            File.Delete(path);
        }
    }
}