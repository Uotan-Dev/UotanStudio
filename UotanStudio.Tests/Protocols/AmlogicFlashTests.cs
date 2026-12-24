using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Hash.Crc32Register;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AmlogicFlashTests
{
    private static readonly byte[] V2Identify = [0x02, 0x04, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00];
    private static readonly byte[] SplIdentify = [0x02, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00];
    private static readonly byte[] BootRomIdentify = [0x00, 0x07, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00];
    private static readonly string SystemDigest = "sha1sum " + new string((char)0x61, 40);
    private static readonly string BootDigest = "sha1sum " + new string((char)0x62, 40);

    [Fact]
    public async Task LoadAsync_ClassifiesEntriesAndKeepsBackupTargetsWritable()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);

            Assert.Equal(2u, plan.Version);
            Assert.Equal(8u, plan.Alignment);
            Assert.Equal(7, plan.Entries.Count);
            Assert.Equal(2, plan.BootEntries.Count);
            Assert.Single(plan.IgnoredEntries);
            Assert.Equal("aml_sdc_burn.UBOOT", plan.IgnoredEntries[0]);
            Assert.Equal(2, plan.BackupEntries.Count);
            Assert.Contains("system_backup.PARTITION", plan.BackupEntries);
            Assert.Contains("UBOOT.USB", plan.BackupEntries);
            Assert.Equal(5, plan.WritableEntries.Count);

            var system = plan.WritableEntries.Single(entry => entry.SubType == "system");
            var backup = plan.WritableEntries.Single(entry => entry.SubType == "system_backup");
            Assert.Equal(system.Offset, backup.Offset);
            Assert.Equal(system.SizeBytes, backup.SizeBytes);
            Assert.Equal("sparse", backup.StorageFormat);
            Assert.Contains(plan.WritableEntries, entry => entry.Kind == AmlogicFlashEntryKind.Storage
                && entry.SubType == "boot" && entry.StorageFormat == "normal");

            var ddr = plan.WritableEntries.Single(entry => entry.SubType == "DDR");
            var uboot = plan.WritableEntries.Single(entry => entry.SubType == "UBOOT");
            Assert.Equal(ddr.Offset, uboot.Offset);

            Assert.NotNull(plan.FindVerifyRecord(system));
            Assert.Null(plan.FindVerifyRecord(backup));
            Assert.Equal(SystemDigest, await plan.ReadVerifyTextAsync(plan.FindVerifyRecord(system)!,
                TestContext.Current.CancellationToken));
            Assert.False(plan.IsWriteConfirmed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_AcceptsAnyMultipleOfFourAlignment()
    {
        var path = WriteImage(alignment: 12);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);

            Assert.Equal(12u, plan.Alignment);
            Assert.Equal(5, plan.WritableEntries.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_ConfirmationRequiresTheExactPhrase()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);

            Assert.Throws<InvalidOperationException>(() => plan.ConfirmWrites("flash"));
            Assert.False(plan.IsWriteConfirmed);
            Assert.Same(plan, plan.ConfirmWrites());
            Assert.True(plan.IsWriteConfirmed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_RejectsATruncatedContainer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"uotan-amlogic-{Guid.NewGuid():N}.img");
        await File.WriteAllBytesAsync(path, new byte[10], TestContext.Current.CancellationToken);
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LoadAsync_RejectsAMissingImage()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => AmlogicFlashPlan.LoadAsync(
            Path.Combine(Path.GetTempPath(), $"uotan-amlogic-missing-{Guid.NewGuid():N}.img"),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenBootFipAsync_UsesOneBlobWhenTheUBootEntryReusesTheDdrRange()
    {
        var path = WriteImage(sharedBootRange: true);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);

            await using var fip = await plan.OpenBootFipAsync(TestContext.Current.CancellationToken);
            var buffer = new byte[fip.Length];
            await fip.ReadExactlyAsync(buffer, TestContext.Current.CancellationToken);

            Assert.Equal(64, buffer.Length);
            Assert.True(buffer.AsSpan(16).StartsWith("@AML"u8));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenBootFipAsync_ConcatenatesDistinctBootBlobsWithTheDdrStageFirst()
    {
        var path = WriteImage(sharedBootRange: false);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);

            await using var fip = await plan.OpenBootFipAsync(TestContext.Current.CancellationToken);
            var buffer = new byte[fip.Length];
            await fip.ReadExactlyAsync(buffer, TestContext.Current.CancellationToken);

            Assert.Equal(128, buffer.Length);
            Assert.True(buffer.AsSpan(16).StartsWith("@AML"u8));
            Assert.True(buffer.AsSpan(64).StartsWith("AMLC"u8));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_WithoutAnArmedPlan_FailsBeforeAnyDeviceIo()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            var transport = new StageTransport(V2Identify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                session.FlashAsync(plan, null, TestContext.Current.CancellationToken));
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x30);
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x32);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_RejectsACorruptedImageBeforeAnyDeviceIo()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var boot = plan.WritableEntries.Single(entry => entry.SubType == "boot");
            var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            bytes[boot.Offset] ^= 0xFF;
            await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
            var transport = new StageTransport(V2Identify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            var exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
                session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken));

            Assert.Contains("verification", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x30);
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x32);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_RunsTheReferenceStorageSequence()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var transport = new StageTransport(V2Identify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            await session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken);

            var commands = transport.ControlOuts
                .Where(control => control.Request == 0x30)
                .Select(control => Decode(control.Data))
                .ToList();
            Assert.Equal(new[]
            {
                "disk_initial 0",
                "download store boot normal 0x200",
                "download store system sparse 0x400",
                "download store system_backup sparse 0x400",
                "save_setting",
                "burn_complete 1",
                "reset"
            }, commands);
            Assert.Equal(3, transport.ControlOuts.Count(control => control.Request == 0x32));
            Assert.Equal(3, transport.BulkWrites.Count(write => write.Length is 0x200 or 0x400));
            Assert.Contains(transport.ControlOuts, control => control.Request == 0x34);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_WritesDtbEntryThroughMemoryMedia()
    {
        var path = WriteImage(includeDtb: true);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var transport = new StageTransport(V2Identify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            await session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken);

            var commands = transport.ControlOuts
                .Where(control => control.Request == 0x30)
                .Select(control => Decode(control.Data))
                .ToList();
            Assert.Equal(new[]
            {
                "disk_initial 0",
                "download store boot normal 0x200",
                "download store system sparse 0x400",
                "download store system_backup sparse 0x400",
                "download mem dtb normal 0x200",
                "save_setting",
                "burn_complete 1",
                "reset"
            }, commands);
            Assert.Equal(4, transport.ControlOuts.Count(control => control.Request == 0x32));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_WhenBurnCompleteIsRejected_ReportsTheDeviceFailure()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var transport = new StageTransport(V2Identify);
            for (var index = 0; index < 5; index++)
            {
                transport.StatusReplies.Enqueue("success");
            }

            transport.StatusReplies.Enqueue("failed:refused");
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            var exception = await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
                session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken));

            Assert.Contains("failed:refused", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_AtTheSplWithoutPlatformConfig_FailsBeforeWritingStorage()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var transport = new StageTransport(SplIdentify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            var exception = await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
                session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken));
            Assert.Contains("platform.conf", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x30);
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x32);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_AtTheBootRom_LoadsTheFipAndRequiresAReopen()
    {
        var path = WriteImage(sharedBootRange: true);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var transport = new StageTransport(BootRomIdentify);
            transport.BulkReads.Enqueue(BuildCbw(requestType: 0, sequence: 3, dataSize: 64, offset: 0));
            transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
            transport.BulkReads.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
            transport.BulkReads.Enqueue(BuildCbw(requestType: 1, sequence: 3, dataSize: 0, offset: 0));
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            var exception = await Assert.ThrowsAsync<AmlogicStageTransitionException>(() =>
                session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken));

            Assert.Equal(AmlogicBootStage.BootRom, exception.Stage);
            Assert.Contains(transport.ControlOuts, control => control.Request == 0x50);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task VerifyAsync_SendsOneDigestCommandPerRecordedPartition()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            var transport = new StageTransport(V2Identify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);

            await session.VerifyAsync(plan, null, TestContext.Current.CancellationToken);

            var commands = transport.ControlOuts
                .Where(control => control.Request == 0x34)
                .Select(control => Decode(control.Data))
                .ToList();
            Assert.Equal(new[] { $"verify {BootDigest}", $"verify {SystemDigest}" }, commands);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task VerifyAsync_IsRefusedOutsideTheV2BurningStage()
    {
        var path = WriteImage();
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            var transport = new StageTransport(SplIdentify);
            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);

            await Assert.ThrowsAsync<AmlogicProtocolException>(() =>
                session.VerifyAsync(plan, null, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string Decode(byte[] data)
    {
        var terminator = Array.IndexOf(data, (byte)0);
        return Encoding.ASCII.GetString(terminator >= 0 ? data.AsSpan(0, terminator) : data);
    }

    private static byte[] BuildCbw(byte requestType, uint sequence, uint dataSize, uint offset)
    {
        var cbw = new byte[512];
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(4), sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(8), dataSize);
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(12), offset);
        cbw[16] = 1;
        cbw[17] = requestType;
        return cbw;
    }

    [Fact]
    public async Task LoadAsync_ReadsTheGxlPlatformConfigurationAddresses()
    {
        var path = WriteImage(includePlatformConfig: true);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);

            Assert.NotNull(plan.PlatformConfig);
            Assert.Equal(0x0811u, plan.PlatformConfig.Platform);
            Assert.Equal(0xD9000000u, plan.PlatformConfig.DdrLoad);
            Assert.Equal(0xD9000000u, plan.PlatformConfig.DdrRun);
            Assert.Equal(0x0200C000u, plan.PlatformConfig.UbootLoad);
            Assert.Equal(0xD9000000u, plan.PlatformConfig.UbootRun);
            Assert.Equal(0xD900C000u, plan.PlatformConfig.Bl2ParaAddress);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task FlashAsync_AtTheSplLoadsUbootAndDdrThenRunsTheGxlHandoff()
    {
        var path = WriteImage(sharedBootRange: false, includePlatformConfig: true);
        try
        {
            var plan = await AmlogicFlashPlan.LoadAsync(path, TestContext.Current.CancellationToken);
            plan.ConfirmWrites();
            var transport = new StageTransport(SplIdentify);
            var memory = new byte[512];
            BinaryPrimitives.WriteUInt32LittleEndian(memory, 0x7856EFAB);
            BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(12), 0);
            for (var offset = 0; offset < memory.Length; offset += 64)
            {
                transport.MemoryReads.Enqueue(memory.AsSpan(offset, 64).ToArray());
            }

            var session = await AmlogicDeviceSession.OpenAsync(transport, TestContext.Current.CancellationToken);
            var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };

            await Assert.ThrowsAsync<AmlogicStageTransitionException>(() =>
                session.FlashAsync(plan, options, null, TestContext.Current.CancellationToken));

            Assert.Equal(5, transport.ControlOuts.Count(control => control.Request == 0x11));
            Assert.Equal(5, transport.BulkWrites.Count);
            Assert.Equal(64, transport.BulkWrites[0].Length);
            Assert.Equal(64, transport.BulkWrites[1].Length);
            var ddrParameters = transport.BulkWrites[2];
            Assert.Equal(100, ddrParameters.Length);
            Assert.Equal(0x3412CDABu, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters));
            Assert.Equal(0x200u, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters.AsSpan(4)));
            Assert.Equal(0xC0E0u, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters.AsSpan(8)));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters.AsSpan(24)));
            Assert.Equal(0x0200C000u, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters.AsSpan(28)));
            Assert.Equal(64u, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters.AsSpan(32)));
            Assert.Equal(0x434C4D41u, BinaryPrimitives.ReadUInt32LittleEndian(ddrParameters.AsSpan(36)));
            Assert.Equal(64, transport.BulkWrites[3].Length);
            var ubootParameters = transport.BulkWrites[4];
            Assert.Equal(36, ubootParameters.Length);
            Assert.Equal(0xC0E1u, BinaryPrimitives.ReadUInt32LittleEndian(ubootParameters.AsSpan(8)));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(ubootParameters.AsSpan(24)));
            Assert.Equal(0x0200C000u, BinaryPrimitives.ReadUInt32LittleEndian(ubootParameters.AsSpan(28)));
            Assert.Equal(64u, BinaryPrimitives.ReadUInt32LittleEndian(ubootParameters.AsSpan(32)));
            var runs = transport.ControlOuts.Where(control => control.Request == 0x05).ToArray();
            Assert.Equal(2, runs.Length);
            Assert.All(runs, run =>
                Assert.Equal(0xD9000010u, BinaryPrimitives.ReadUInt32LittleEndian(run.Data)));
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x30);
            Assert.DoesNotContain(transport.ControlOuts, control => control.Request == 0x32);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteImage(bool sharedBootRange = true, uint alignment = 8, bool includeDtb = false,
        bool includePlatformConfig = false)
    {
        const int headerSize = 64;
        const int recordSize = 576;
        const int typeLength = 256;
        var ddr = new byte[64];
        "@AML"u8.CopyTo(ddr.AsSpan(16));
        var uboot = new byte[64];
        "AMLC"u8.CopyTo(uboot);
        var boot = new byte[512];
        var system = new byte[1024];
        var items = new List<(string Main, string Sub, byte[] Data, uint FileType, bool IsVerify, int ReuseIndex)>
        {
            ("USB", "DDR", ddr, 0u, false, -1),
            ("USB", "UBOOT", uboot, 0u, false, sharedBootRange ? 0 : -1),
            ("PARTITION", "boot", boot, 0u, false, -1),
            ("PARTITION", "system", system, 0xFEu, false, -1),
            ("VERIFY", "system", Encoding.ASCII.GetBytes(SystemDigest), 0u, true, -1),
            ("VERIFY", "boot", Encoding.ASCII.GetBytes(BootDigest), 0u, true, -1),
            ("UBOOT", "aml_sdc_burn", new byte[16], 0u, false, -1),
            ("PARTITION", "system_backup", system, 0xFEu, false, 3)
        };
        if (includeDtb)
        {
            items.Add(("dtb", "meson1", new byte[512], 0u, false, -1));
        }

        if (includePlatformConfig)
        {
            items.Add(("conf", "platform", Encoding.ASCII.GetBytes(
                "Platform:0x0811\nDDRLoad:0xd9000000\nDDRRun:0xd9000000\nUbootLoad:0x200c000\n"
                + "UbootRun:0xd9000000\nbl2ParaAddr=0xd900c000\n"), 0u, false, -1));
        }

        var tableEnd = headerSize + (items.Count * recordSize);
        var offsets = new long[items.Count];
        var position = (long)tableEnd;
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].ReuseIndex >= 0)
            {
                offsets[index] = offsets[items[index].ReuseIndex];
                continue;
            }

            position = (position + alignment - 1) / alignment * alignment;
            offsets[index] = position;
            position += items[index].Data.Length;
        }

        var image = new byte[position];
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), 0x27B51956);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(12), (ulong)image.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(20), alignment);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(24), (uint)items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            var record = image.AsSpan(headerSize + (index * recordSize), recordSize);
            var item = items[index];
            BinaryPrimitives.WriteUInt32LittleEndian(record, (uint)index);
            BinaryPrimitives.WriteUInt32LittleEndian(record[4..], item.FileType);
            BinaryPrimitives.WriteUInt64LittleEndian(record[16..], (ulong)offsets[index]);
            BinaryPrimitives.WriteUInt64LittleEndian(record[24..], (ulong)item.Data.Length);
            Encoding.ASCII.GetBytes(item.Main).CopyTo(record[32..]);
            Encoding.ASCII.GetBytes(item.Sub).CopyTo(record[(32 + typeLength)..]);
            BinaryPrimitives.WriteUInt32LittleEndian(record[544..], item.IsVerify ? 1u : 0u);
            BinaryPrimitives.WriteUInt16LittleEndian(record[548..], item.ReuseIndex >= 0 ? (ushort)1 : (ushort)0);
            BinaryPrimitives.WriteUInt16LittleEndian(record[550..], (ushort)Math.Max(item.ReuseIndex, 0));
            if (item.ReuseIndex < 0)
            {
                item.Data.CopyTo(image.AsSpan(checked((int)offsets[index])));
            }
        }

        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0),
            Crc32Register.Compute(image.AsSpan(4), uint.MaxValue));
        var path = Path.Combine(Path.GetTempPath(), $"uotan-amlogic-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(path, image);
        return path;
    }

    private sealed class StageTransport(byte[] identify) : IAmlogicTransport
    {
        public ushort ProductId => 0xC003;
        public List<(byte Request, ushort Value, ushort Index, byte[] Data)> ControlOuts { get; } = [];
        public List<byte[]> BulkWrites { get; } = [];
        public Queue<byte[]> BulkReads { get; } = new();
        public Queue<byte[]> MemoryReads { get; } = new();
        public Queue<string> StatusReplies { get; } = new();
        public byte LastControlRequest { get; private set; }

        public Task<int> ControlOutAsync(byte request, ushort value, ushort index, ReadOnlyMemory<byte> data,
            int timeoutMs, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastControlRequest = request;
            ControlOuts.Add((request, value, index, data.ToArray()));
            return Task.FromResult(data.Length);
        }

        public Task<int> ControlInAsync(byte request, ushort value, ushort index, Memory<byte> buffer, int timeoutMs,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastControlRequest = request;
            byte[] source = request switch
            {
                0x20 => identify,
                0x31 => Encoding.ASCII.GetBytes(StatusReplies.Count > 0 ? StatusReplies.Dequeue() : "success"),
                0x02 => MemoryReads.Count > 0 ? MemoryReads.Dequeue() : Encoding.ASCII.GetBytes("G12A"),
                _ => throw new InvalidOperationException($"Unexpected control-in 0x{request:X2}.")
            };
            var length = Math.Min(source.Length, buffer.Length);
            source.AsSpan(0, length).CopyTo(buffer.Span);
            return Task.FromResult(length);
        }

        public Task<int> BulkWriteAsync(ReadOnlyMemory<byte> data, int timeoutMs, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BulkWrites.Add(data.ToArray());
            return Task.FromResult(data.Length);
        }

        public Task<int> BulkReadAsync(Memory<byte> buffer, int timeoutMs, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = BulkReads.Count > 0
                ? BulkReads.Dequeue()
                : Encoding.ASCII.GetBytes(LastControlRequest == 0x32 ? "OK!!" : "success");
            var length = Math.Min(source.Length, buffer.Length);
            source.AsSpan(0, length).CopyTo(buffer.Span);
            return Task.FromResult(length);
        }
    }
}