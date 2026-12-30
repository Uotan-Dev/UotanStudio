using System.Text;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Flash;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashedlPolicyTests
{
    [Theory]
    [InlineData(EdlRebootTarget.Recovery, "boot-recovery")]
    [InlineData(EdlRebootTarget.Fastbootd, "boot-fastboot")]
    public void CreateControlImage_ModeMatchesOnlyItsOwnCommand(EdlRebootTarget target, string command)
    {
        var expected = new byte[8192];
        Encoding.ASCII.GetBytes(command, expected);
        var image = EdlModeSwitchPlanner.CreateControlImage(target);
        Assert.Equal(expected, image);
        Assert.True(EdlModeSwitchPlanner.MatchesTarget(image, target));
        Assert.Throws<ArgumentOutOfRangeException>(() => EdlModeSwitchPlanner.CreateControlImage(EdlRebootTarget.System));
    }

    [Theory]
    [InlineData(512, 16)]
    [InlineData(4096, 2)]
    public void TryGetControlRange_RequiresExactNameAndAlignedCapacity(int sectorSize, int expectedCount)
    {
        var geometry = new FirehoseStorageGeometry(3, sectorSize, 128);
        var entry = new GptPartition(0, Guid.Empty, Guid.Empty, 32, 63, 0, "misc", 32L * sectorSize, 32L * sectorSize);
        Assert.True(EdlModeSwitchPlanner.TryGetControlRange(geometry, entry, out var start, out var count));
        Assert.Equal((32L, (long)expectedCount), (start, count));
        Assert.False(EdlModeSwitchPlanner.TryGetControlRange(geometry, entry with { Name = "MISC" }, out _, out _));
        Assert.False(EdlModeSwitchPlanner.TryGetControlRange(geometry, entry with { LastLba = 32 }, out _, out _));
        Assert.False(EdlModeSwitchPlanner.TryGetControlRange(geometry, entry with { LastLba = 128 }, out _, out _));
        Assert.False(EdlModeSwitchPlanner.TryGetControlRange(geometry, entry with { ByteLength = 8191 }, out _, out _));
        Assert.False(EdlModeSwitchPlanner.TryGetControlRange(geometry, entry with { ByteOffset = 0 }, out _, out _));
        Assert.False(EdlModeSwitchPlanner.TryGetControlRange(new FirehoseStorageGeometry(3, 3072, 128),
            entry with { ByteOffset = 32 * 3072 }, out _, out _));
    }

    [Fact]
    public void SupportsReboot_OnlyFirehoseEnablesEdlModeSwitches()
    {
        var info = new DeviceInfo(new DetectedDevice
        {
            Key = "edl:test",
            Serial = "test",
            Protocol = DeviceProtocolKind.Edl,
            Transport = DeviceTransportKind.Usb
        });
        foreach (var stage in new[] { EdlProtocolState.Unknown, EdlProtocolState.Sahara, EdlProtocolState.Firehose,
            EdlProtocolState.Streaming })
        {
            info.EdlProtocol = stage;
            Assert.True(info.SupportsReboot("system"));
            Assert.False(info.SupportsReboot("bootloader"));
            foreach (var mode in new[] { "recovery", "fastbootd", "edl", "poweroff" })
            {
                Assert.Equal(stage == EdlProtocolState.Firehose, info.SupportsReboot(mode));
            }
        }
    }

    [Fact]
    public void SupportsReboot_HdcCannotEnterEdlButKeepsRecovery()
    {
        var info = new DeviceInfo(new DetectedDevice
        {
            Key = "hdc:test",
            Serial = "test",
            Protocol = DeviceProtocolKind.Hdc,
            Transport = DeviceTransportKind.Usb
        });

        Assert.True(info.SupportsRecovery);
        Assert.False(info.SupportsEdlReboot);
        Assert.True(info.SupportsReboot("system"));
        Assert.True(info.SupportsReboot("bootloader"));
        Assert.True(info.SupportsReboot("recovery"));
        Assert.False(info.SupportsReboot("edl"));
        Assert.False(info.SupportsReboot("fastbootd"));
        Assert.False(info.SupportsReboot("poweroff"));
    }

    [Fact]
    public void SupportsReboot_AdbAndFastbootStillSupportEdl()
    {
        foreach (var protocol in new[] { DeviceProtocolKind.Adb, DeviceProtocolKind.Fastboot })
        {
            var info = new DeviceInfo(new DetectedDevice
            {
                Key = $"{protocol.ToString().ToLowerInvariant()}:test",
                Serial = "test",
                Protocol = protocol,
                Transport = DeviceTransportKind.Usb
            });

            Assert.True(info.SupportsEdlReboot);
            Assert.True(info.SupportsReboot("edl"));
        }
    }

    [Theory]
    [InlineData(EdlRebootTarget.Recovery, "boot-recovery", false)]
    [InlineData(EdlRebootTarget.Fastbootd, "boot-fastboot", false)]
    [InlineData(EdlRebootTarget.Fastbootd, "boot-recovery", true)]
    public void TryApplyControlFields_RecognizedMode_PreservesUnrelatedMiscBytes(EdlRebootTarget target,
        string command, bool args)
    {
        var image = new byte[8192];
        Encoding.ASCII.GetBytes(command, image);
        if (args)
        {
            "recovery\n--fastboot\n"u8.CopyTo(image.AsSpan(64));
        }

        var expected = image.ToArray();
        var existing = new byte[8192];
        existing[32] = expected[32] = 0x55;
        existing[832] = expected[832] = 0x23;
        existing[2048] = expected[2048] = 0x90;
        existing[^1] = expected[^1] = 0xFA;

        Assert.True(EdlModeSwitchPlanner.TryApplyControlFields(image, target, existing));
        Assert.Equal(expected, existing);
        var wrongMode = target == EdlRebootTarget.Recovery ? EdlRebootTarget.Fastbootd : EdlRebootTarget.Recovery;
        Assert.False(EdlModeSwitchPlanner.MatchesTarget(image, wrongMode));
        Assert.False(EdlModeSwitchPlanner.MatchesTarget(image, EdlRebootTarget.System));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(64)]
    [InlineData(831)]
    public void TryApplyControlFields_ExistingCommand_RefusesWithoutMutating(int offset)
    {
        var image = new byte[8192];
        "boot-recovery"u8.CopyTo(image);
        var existing = new byte[8192];
        existing[offset] = 1;
        var before = existing.ToArray();

        Assert.False(EdlModeSwitchPlanner.TryApplyControlFields(image, EdlRebootTarget.Recovery, existing));
        Assert.Equal(before, existing);
    }

    [Theory]
    [InlineData(8191, false)]
    [InlineData(8192, true)]
    [InlineData(8192, false)]
    [InlineData(8193, false)]
    public async Task ReadControlImageAsync_ValidatesLengthAndContentsBeforeUse(int length, bool extra)
    {
        var token = TestContext.Current.CancellationToken;
        var path = Path.GetTempFileName();
        try
        {
            var image = new byte[length];
            "boot-recovery"u8.CopyTo(image);
            if (extra)
            {
                image[^1] = 1;
            }

            await File.WriteAllBytesAsync(path, image, token);
            var result = await EdlModeSwitchPlanner.ReadControlImageAsync(path, EdlRebootTarget.Recovery, token);
            if (length == 8192 && !extra)
            {
                Assert.Equal(image, result);
            }
            else
            {
                Assert.Null(result);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void IsEdlHazardAllowed_RequiresSeparateFullRegionAuthorizationAndExactLeadingLength()
    {
        var geometry = new FirehoseStorageGeometry(3, 4096, 512);
        var wipe = new FlashBundleHazard("rawprogram0.xml", FlashBundleItemKind.Wipe, geometry, 0, 8);
        var leading = wipe with { Leading = true };
        var policy = new EdlBundleTuning { WipeFirstSectors = 8 };
        Assert.True(FlashViewModel.IsEdlHazardAllowed(leading, policy));
        Assert.False(FlashViewModel.IsEdlHazardAllowed(leading with { Count = 9 }, policy));
        Assert.False(FlashViewModel.IsEdlHazardAllowed(leading with { Start = 1 }, policy));
        Assert.False(FlashViewModel.IsEdlHazardAllowed(wipe, policy));
        var allowed = policy with { ConfirmManifestWipe = true };
        Assert.True(FlashViewModel.IsEdlHazardAllowed(wipe, allowed));
        var all = wipe with { Count = 512 };
        Assert.False(FlashViewModel.IsEdlHazardAllowed(all, allowed));
        Assert.False(FlashViewModel.IsEdlHazardAllowed(all, policy with { AllowEntireStorageWipe = true }));
        var both = allowed with { AllowEntireStorageWipe = true };
        Assert.True(FlashViewModel.IsEdlHazardAllowed(all, both));
        Assert.False(FlashViewModel.IsEdlHazardAllowed(all with { Count = 513 }, both));
        Assert.False(FlashViewModel.IsEdlHazardAllowed(all with { Kind = FlashBundleItemKind.Erase }, allowed));
    }

    [Fact]
    public void RequireConfirmedGeometry_RejectsChangedOrMissingStorage()
    {
        var entry = new WipeManifestEntry { ConfirmedGeometry = new FirehoseStorageGeometry(2, 512, 1024) };
        entry.RequireConfirmedGeometry(new FirehoseStorageGeometry(2, 512, 1024));
        Assert.Throws<InvalidDataException>(() => entry.RequireConfirmedGeometry(null));
        Assert.Throws<InvalidDataException>(() => entry.RequireConfirmedGeometry(new FirehoseStorageGeometry(3, 512, 1024)));
        Assert.Throws<InvalidDataException>(() => entry.RequireConfirmedGeometry(new FirehoseStorageGeometry(2, 4096, 1024)));
        Assert.Throws<InvalidDataException>(() => entry.RequireConfirmedGeometry(new FirehoseStorageGeometry(2, 512, 1025)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FlashPackageAsync_DeclineOrChangedGeometry_StopsBeforeFirstStorageWrite(bool changed)
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var first = Path.Combine(directory.FullName, "rawprogram0.xml");
            var second = Path.Combine(directory.FullName, "rawprogram1.xml");
            await File.WriteAllTextAsync(first, "<data><erase label='selected' physical_partition_number='2' start_sector='NUM_DISK_SECTORS-8.' num_partition_sectors='4'/><wipe label='not-selected' all='true'/></data>", token);
            await File.WriteAllTextAsync(second, "<data><wipe physical_partition_number='3' all='true'/></data>", token);
            using var transport = new ScriptedCommTransport();
            const string ack = "<data><response value='ACK'/></data>";
            transport.Enqueue(ack);
            var callbacks = 0;
            transport.OnWrite = bytes =>
            {
                var xml = Encoding.UTF8.GetString(bytes);
                if (xml.Contains("<configure", StringComparison.Ordinal))
                {
                    return [Encoding.UTF8.GetBytes(ack)];
                }

                Assert.Contains("<getstorageinfo", xml);
                var count = callbacks == 0 ? 1024 : 2048;
                var report = "<data><log value='{&quot;storage_info&quot;:{&quot;block_size&quot;:512,&quot;total_blocks&quot;:"
                    + count + "}}'/><response value='ACK'/></data>";
                return [Encoding.UTF8.GetBytes(report)];
            };
            using var session = new EdlSession(transport, new FirehoseConfiguration { SectorSize = 512 });
            var orchestrator = new FlashBundleOrchestrator(session)
            {
                ConfirmPackageAsync = (preview, _) =>
                {
                    callbacks++;
                    Assert.Collection(preview,
                        item => Assert.Equal((FlashBundleItemKind.Erase, 2, 1016L, 4L),
                            (item.Kind, item.Geometry!.PhysicalPartitionNumber, item.Start, item.Count)),
                        item => Assert.Equal((true, 2, 0L, 3L),
                            (item.Leading, item.Geometry!.PhysicalPartitionNumber, item.Start, item.Count)),
                        item => Assert.Equal((FlashBundleItemKind.Wipe, 3, 0L, 1024L),
                            (item.Kind, item.Geometry!.PhysicalPartitionNumber, item.Start, item.Count)));
                    return Task.FromResult(changed);
                }
            };
            FlashBundleOptions[] options =
            [
                new() { RawProgramPath = first, ImageDirectory = directory.FullName, Labels = ["selected"], WipeFirstSectors = 3 },
                new() { RawProgramPath = second, ImageDirectory = directory.FullName, AllowEntireStorageWipe = true,
                    WipeConfirmation = new WipeConfirmation("WIPE") }
            ];

            if (changed)
            {
                var result = Assert.Single(await orchestrator.FlashPackageAsync(options, cancellationToken: token));
                Assert.False(result.IsSuccess);
                Assert.Contains(result.Errors, message => message.Contains("geometry changed after package confirmation",
                    StringComparison.Ordinal));
            }
            else
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => orchestrator.FlashPackageAsync(options,
                    cancellationToken: token));
            }

            Assert.Equal(1, callbacks);
            Assert.All(transport.Writes, bytes =>
            {
                var text = Encoding.UTF8.GetString(bytes);
                Assert.True(text.Contains("<configure", StringComparison.Ordinal) ||
                    text.Contains("<getstorageinfo", StringComparison.Ordinal));
            });
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}