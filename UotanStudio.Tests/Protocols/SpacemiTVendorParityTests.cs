using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Parity checks against the SpacemiT K3 vendor fastboot script and its U-Boot fastboot implementation:
/// the boot-chain/storage split at the last continue, per-action timeouts, the K3 EC firmware stage, the
/// GPT bootinfo hidden default, the YAML timeout units and action shape, and gzip source verification.
/// Every fixture lives under %TEMP% and is removed afterwards.
/// <para>对照 SpacemiT K3 厂商 fastboot 脚本与 U-Boot fastboot 实现的对齐校验：最后一个 continue 处的
/// 引导链/存储切分、按动作超时、K3 EC 固件暂存、GPT bootinfo 默认隐藏、YAML 超时单位与动作形态，以及
/// gzip 源校验。所有夹具位于 %TEMP% 并在使用后删除。</para>
/// </summary>
public sealed class SpacemiTVendorParityTests : IDisposable
{
    private readonly string _root;

    public SpacemiTVendorParityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"uotan-spacemit-parity-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    /// <remarks>
    /// The vendor K3 script splits the handover at its last <c>continue</c>: the storage scope must run only the
    /// post-handover actions, which include staging the EC firmware and issuing <c>oem ec:flash</c>, while the
    /// pre-handover boot-chain getvars, USB switch and staging never run.
    /// <para>厂商 K3 脚本在最后一个 <c>continue</c> 处切分移交：存储范围只执行移交后的动作，其中包含暂存 EC
    /// 固件并发送 <c>oem ec:flash</c>；移交前的引导链 getvar、USB 切换与暂存绝不执行。</para>
    /// </remarks>
    [Fact]
    public void Flasher_StorageScope_RunsOnlyPostContinueActionsIncludingEcStaging()
    {
        File.WriteAllText(Path.Combine(_root, "fastboot.yaml"), """
        version: 1.0
        support:
          - 'k3'
        actions:
          - getvar:
              args: 'version-brom'
              set: 'version'
              skip_fail: true
          - stage:
              file: 'factory/FSBL.bin'
              skip_when: "not temp.version"
          - continue:
              skip_when: "not temp.version"
          - getvar:
              args: 'version'
              set: 'version'
              skip_fail: true
              retry: 3
          - oem:
              args: 'speed:super-speed'
              skip_when: "not temp.version"
              skip_fail: true
          - stage:
              file: 'u-boot.itb'
              skip_when: "not temp.version"
          - continue:
              skip_when: "not temp.version"
          - stage:
              file: 'ec.bin'
              skip_fail: true
          - oem:
              args: 'ec:flash'
              skip_fail: true
          - getvar:
              args: 'mtd-size'
              set_var: 'size0'
              skip_fail: true
          - getvar:
              args: 'blk-size'
              set_var: 'size1'
          - multi_flash:
              retry: 1
              relate_partition: ['partition_{size0}.json', 'partition_{size1}.json']
        """);
        var ec = "EC-FIRMWARE"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_root, "ec.bin"), ec);
        var env = "ENV-PAYLOAD"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_root, "env.bin"), env);
        File.WriteAllText(Path.Combine(_root, "partition_universal.json"),
            """{"format":"gpt","partitions":[{"name":"env","offset":"0","size":"64K","image":"env.bin"}]}""");

        var transport = new ScriptedTransport(new Dictionary<string, string>
        {
            ["getvar:version-brom"] = "FAILVariable not implemented",
            ["getvar:version"] = "OKAY0.4",
            ["getvar:mtd-size"] = "OKAYNULL",
            ["getvar:blk-size"] = "OKAYuniversal",
            ["getvar:max-download-size"] = "OKAY0x00100000",
            ["oem ec:flash"] = "OKAY",
            ["flash:gpt"] = "OKAY",
            ["flash:env"] = "OKAY",
        });
        var session = new FastbootSession(transport);
        var options = ConfirmedOptions();
        options.Scope = SpacemiTFlashScope.Storage;
        new SpacemiTFlasher(SpacemiTFlashPackage.Load(_root), options).Execute(
            session, _ => session, cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain("continue", transport.Commands);
        Assert.DoesNotContain("oem speed:super-speed", transport.Commands);
        Assert.Single(transport.Commands, command => command == "getvar:version");
        Assert.Single(transport.Commands, command => command == "getvar:version-brom");
        Assert.Contains("oem ec:flash", transport.Commands);
        Assert.Contains("flash:gpt", transport.Commands);
        Assert.Contains("flash:env", transport.Commands);
        Assert.Equal(3, transport.Downloads.Count);
        Assert.Contains(transport.Downloads, download => download.SequenceEqual(ec));
        Assert.Contains(transport.Downloads, download => download.SequenceEqual(env));
    }

    /// <remarks>
    /// The vendor script assigns a timeout to the <c>multi_flash</c> action, so the table write and every
    /// partition flash command it drives must use that response budget instead of the session default.
    /// <para>厂商脚本为 <c>multi_flash</c> 动作指定了超时，因此该动作驱动的写表命令与每个分区刷写命令都必须
    /// 使用该响应预算而不是会话默认值。</para>
    /// </remarks>
    [Fact]
    public void Flasher_MultiFlashActionTimeoutBoundsFlashCommands()
    {
        File.WriteAllText(Path.Combine(_root, "fastboot.yaml"), """
        version: 1.0
        actions:
          - getvar:
              args: 'mtd-size'
              set_var: 'size0'
              skip_fail: true
          - multi_flash:
              retry: 1
              timeout:
                seconds: 7
              relate_partition: ['partition_{size0}.json']
        """);
        File.WriteAllText(Path.Combine(_root, "partition_4M.json"),
            """{"format":"mtd","partitions":[{"name":"env","offset":"0","size":"64K","image":"env.bin"}]}""");
        File.WriteAllBytes(Path.Combine(_root, "env.bin"), "ENV-PAYLOAD"u8.ToArray());
        var transport = new ScriptedTransport(new Dictionary<string, string>
        {
            ["getvar:mtd-size"] = "OKAY4M",
            ["getvar:max-download-size"] = "OKAY0x00100000",
            ["flash:mtd"] = "OKAY",
            ["flash:env"] = "OKAY",
        });
        var session = new FastbootSession(transport);
        new SpacemiTFlasher(SpacemiTFlashPackage.Load(_root), ConfirmedOptions()).Execute(
            session, _ => session, cancellationToken: TestContext.Current.CancellationToken);

        var flashTimeouts = transport.ResponseTimeouts
            .Where(entry => entry.Command is "flash:mtd" or "flash:env")
            .ToArray();
        Assert.Equal(2, flashTimeouts.Length);
        Assert.All(flashTimeouts, entry => Assert.InRange(entry.TimeoutMs, 6000, 7000));
    }

    /// <remarks>
    /// Erase and direct flash actions carry their own per-attempt timeout; both wire commands must honour it.
    /// <para><c>erase</c> 与直接 <c>flash</c> 动作各自携带每次尝试的超时；两条线上命令都必须遵守它。</para>
    /// </remarks>
    [Fact]
    public void Flasher_EraseAndDirectFlashActionsHonorActionTimeout()
    {
        File.WriteAllText(Path.Combine(_root, "fastboot.yaml"), """
        version: 1.0
        actions:
          - erase:
              partition: 'env'
              timeout:
                seconds: 5
          - flash:
              partition: 'env'
              file: 'env.bin'
              timeout:
                seconds: 6
        """);
        var env = "ENV-PAYLOAD"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_root, "env.bin"), env);
        var transport = new ScriptedTransport(new Dictionary<string, string>
        {
            ["getvar:max-download-size"] = "OKAY0x00100000",
            ["erase:env"] = "OKAY",
            ["flash:env"] = "OKAY",
        });
        var session = new FastbootSession(transport);
        new SpacemiTFlasher(SpacemiTFlashPackage.Load(_root), ConfirmedOptions()).Execute(
            session, _ => session, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("erase:env", transport.Commands);
        Assert.Contains("flash:env", transport.Commands);
        Assert.Contains(transport.Downloads, download => download.SequenceEqual(env));
        var eraseTimeouts = transport.ResponseTimeouts.Where(entry => entry.Command == "erase:env").ToArray();
        var flashTimeouts = transport.ResponseTimeouts.Where(entry => entry.Command == "flash:env").ToArray();
        Assert.Single(eraseTimeouts);
        Assert.Single(flashTimeouts);
        Assert.InRange(eraseTimeouts[0].TimeoutMs, 4000, 5000);
        Assert.InRange(flashTimeouts[0].TimeoutMs, 5500, 6000);
    }

    /// <remarks>
    /// A gzip source image reaches the device as its decompressed content, so post-flash verification must hash
    /// that content rather than the compressed file bytes.
    /// <para>gzip 源镜像到达设备的是其解压内容，因此烧写后校验必须对解压内容计算摘要而不是压缩文件字节。</para>
    /// </remarks>
    [Fact]
    public void Flasher_VerifyAfterFlash_ComparesGzipSourceAgainstDecompressedContent()
    {
        File.WriteAllText(Path.Combine(_root, "fastboot.yaml"), """
        version: 1.0
        actions:
          - getvar:
              args: 'mtd-size'
              set_var: 'size0'
              skip_fail: true
          - multi_flash:
              retry: 1
              relate_partition: ['partition_{size0}.json']
        """);
        File.WriteAllText(Path.Combine(_root, "partition_4M.json"),
            """{"format":"mtd","partitions":[{"name":"data","offset":"0","size":"-","image":"data.gz"}]}""");
        var payload = new byte[600];
        RandomNumberGenerator.Fill(payload);
        File.WriteAllBytes(Path.Combine(_root, "data.gz"), CompressionService.Compress(payload, CompressionFormat.Gzip));
        var transport = new ScriptedTransport(new Dictionary<string, string>
        {
            ["getvar:mtd-size"] = "OKAY4M",
            ["getvar:max-download-size"] = "OKAY0x00100000",
            ["flash:mtd"] = "OKAY",
            ["flash:data"] = "OKAY",
        });
        transport.StagedReads["oem read:data"] = payload;
        var session = new FastbootSession(transport);
        var options = ConfirmedOptions();
        options.VerifyAfterFlash = true;
        var progress = new RecordingFlashProgress();
        new SpacemiTFlasher(SpacemiTFlashPackage.Load(_root), options).Execute(
            session, _ => session, progress, TestContext.Current.CancellationToken);

        Assert.Contains("oem read:data", transport.Commands);
        Assert.Contains(progress.Reports, report =>
            report.Phase == "verify-partition" && report.Partition == "data" && report.BytesCompleted == payload.LongLength);
    }

    /// <remarks>
    /// A YAML <c>reboot</c> action carries its target and its own timeout; both the target command and its
    /// response budget must reach the session reboot call.
    /// <para>YAML <c>reboot</c> 动作携带目标与自身超时；目标命令及其响应预算都必须传给会话的重启调用。</para>
    /// </remarks>
    [Fact]
    public void Flasher_RebootActionUsesItsTimeoutAndTarget()
    {
        File.WriteAllText(Path.Combine(_root, "fastboot.yaml"), """
        version: 1.0
        actions:
          - reboot:
              timeout:
                seconds: 8
          - reboot:
              target: 'recovery'
              timeout:
                seconds: 4
        """);
        var transport = new ScriptedTransport(new Dictionary<string, string>
        {
            ["reboot"] = "OKAY",
            ["reboot-recovery"] = "OKAY",
        });
        var session = new FastbootSession(transport);
        new SpacemiTFlasher(SpacemiTFlashPackage.Load(_root), ConfirmedOptions()).Execute(
            session, _ => session, cancellationToken: TestContext.Current.CancellationToken);

        var rebootTimeout = transport.ResponseTimeouts.Where(entry => entry.Command == "reboot").ToArray();
        var recoveryTimeout = transport.ResponseTimeouts.Where(entry => entry.Command == "reboot-recovery").ToArray();
        Assert.Single(rebootTimeout);
        Assert.Single(recoveryTimeout);
        Assert.InRange(rebootTimeout[0].TimeoutMs, 7000, 8000);
        Assert.InRange(recoveryTimeout[0].TimeoutMs, 3000, 4000);
    }

    /// <remarks>
    /// The post-flash reboot option has no action timeout of its own, so it must keep the session default
    /// rather than borrowing any script value or requiring a timeout argument.
    /// <para>烧录后重启选项没有自己的动作超时，因此必须沿用会话默认值，而不是借用脚本值或要求传入超时。</para>
    /// </remarks>
    [Fact]
    public void Flasher_RebootAfterFlash_UsesSessionDefaultTimeout()
    {
        File.WriteAllText(Path.Combine(_root, "fastboot.yaml"), """
        version: 1.0
        actions: []
        """);
        var transport = new ScriptedTransport(new Dictionary<string, string>
        {
            ["reboot"] = "OKAY",
        });
        var session = new FastbootSession(transport);
        var options = ConfirmedOptions();
        options.RebootAfterFlash = true;
        new SpacemiTFlasher(SpacemiTFlashPackage.Load(_root), options).Execute(
            session, _ => session, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("reboot", transport.Commands);
        var rebootTimeout = transport.ResponseTimeouts.Where(entry => entry.Command == "reboot").ToArray();
        Assert.Single(rebootTimeout);
        Assert.InRange(rebootTimeout[0].TimeoutMs, 29000, 30000);
    }

    /// <remarks>
    /// The vendor timeout parser accepts hours, minutes and seconds and rejects a non-map timeout.
    /// <para>厂商超时解析接受小时、分钟与秒，并拒绝非映射形式的 timeout。</para>
    /// </remarks>
    [Fact]
    public void FlashScript_ParsesHoursTimeoutAndRejectsMalformedTimeouts()
    {
        var script = SpacemiTFlashScript.Parse(new MemoryStream(Encoding.UTF8.GetBytes("""
        actions:
          - stage:
              file: 'factory/FSBL.bin'
              timeout:
                hours: 1
                minutes: 2
                seconds: 3
          - oem:
              args: 'ec:flash'
              timeout:
                milliseconds: 250
        """)));
        var stage = Assert.IsType<SpacemiTStageAction>(script.Actions[0]);
        Assert.Equal(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(3), stage.Timeout);
        var oem = Assert.IsType<SpacemiTOemAction>(script.Actions[1]);
        Assert.Equal(TimeSpan.FromMilliseconds(250), oem.Timeout);
        Assert.Throws<InvalidDataException>(() => SpacemiTFlashScript.Parse(new MemoryStream(Encoding.UTF8.GetBytes(
            "actions:\n  - continue:\n      timeout: 5\n"))));
        Assert.Throws<InvalidDataException>(() => SpacemiTFlashScript.Parse(new MemoryStream(Encoding.UTF8.GetBytes(
            "actions:\n  - continue:\n      timeout:\n        days: 1\n"))));
        Assert.Throws<InvalidDataException>(() => SpacemiTFlashScript.Parse(new MemoryStream(Encoding.UTF8.GetBytes(
            "actions:\n  - continue:\n      timeout:\n        hours: 1000000\n"))));
    }

    /// <remarks>
    /// The vendor parser rejects an action entry that carries more than one action type instead of silently
    /// choosing the first one.
    /// <para>厂商解析器拒绝携带多个动作类型的动作条目，而不是静默选第一个。</para>
    /// </remarks>
    [Fact]
    public void FlashScript_RejectsActionWithMultipleActionTypes()
    {
        const string yaml = """
        actions:
          - getvar:
              args: 'version'
            stage:
              file: 'factory/FSBL.bin'
        """;
        Assert.Throws<InvalidDataException>(() =>
            SpacemiTFlashScript.Parse(new MemoryStream(Encoding.UTF8.GetBytes(yaml))));
    }

    /// <remarks>
    /// The device parser marks every GPT entry whose name begins with <c>bootinfo</c> hidden even without the
    /// flag, while an MTD table has no hidden concept.
    /// <para>设备端解析器把名称以 <c>bootinfo</c> 开头的 GPT 条目即使无标志也标为 hidden，而 MTD 表没有
    /// hidden 概念。</para>
    /// </remarks>
    [Fact]
    public void PartitionTable_GptBootinfoNameIsHiddenWithoutFlag()
    {
        var gpt = SpacemiTPartitionTable.Parse(new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"format\":\"gpt\",\"partitions\":[" +
            "{\"name\":\"bootinfo\",\"offset\":\"1M\",\"size\":\"128K\",\"image\":\"factory/bootinfo_spinor.bin\"}," +
            "{\"name\":\"bootinfo_extra\",\"offset\":\"2M\",\"size\":\"64K\"}," +
            "{\"name\":\"env\",\"offset\":\"4M\",\"size\":\"64K\"}]}")));
        Assert.True(gpt.Partitions[0].Hidden);
        Assert.True(gpt.Partitions[1].Hidden);
        Assert.False(gpt.Partitions[2].Hidden);
        var mtd = SpacemiTPartitionTable.Parse(new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"format\":\"mtd\",\"partitions\":[{\"name\":\"bootinfo\",\"offset\":\"0\",\"size\":\"128K\"}]}")));
        Assert.False(mtd.Partitions[0].Hidden);
    }

    private static SpacemiTFlashOptions ConfirmedOptions() => new()
    {
        FlashConfirmation = SpacemiTFlashOptions.RequiredConfirmation,
        ReEnumerateSettleMs = 0,
    };

    private sealed class RecordingFlashProgress : IProgress<SpacemiTFlashProgress>
    {
        private readonly List<SpacemiTFlashProgress> _reports = [];

        public IReadOnlyList<SpacemiTFlashProgress> Reports
        {
            get
            {
                lock (_reports)
                {
                    return [.. _reports];
                }
            }
        }

        public void Report(SpacemiTFlashProgress value)
        {
            lock (_reports)
            {
                _reports.Add(value);
            }
        }
    }

    private sealed class ScriptedTransport(Dictionary<string, string> answers) : ICommTransport
    {
        private readonly Queue<byte[]> _replies = [];
        private readonly List<byte> _payload = [];
        private long _dataExpected;
        private byte[]? _pendingUpload;
        private string? _lastCommand;

        public List<string> Commands { get; } = [];

        public List<byte[]> Downloads { get; } = [];

        /// <summary>
        /// Response read timeouts the session requested for each written command, in write/read order.
        /// <para>会话为每条已写命令所请求的响应读取超时，按写入/读取顺序排列。</para>
        /// </summary>
        public List<(string Command, int TimeoutMs)> ResponseTimeouts { get; } = [];

        /// <summary>
        /// Read-back payloads keyed by the <c>oem read:…</c> command that stages them: writing that
        /// command answers OKAY with the scripted text (or an auto-computed hex size) and holds the
        /// payload for the following <c>upload</c>.
        /// <para>以暂存它们的 <c>oem read:…</c> 命令为键的回读负载：写入该命令时以脚本化文本（或自动
        /// 计算的十六进制长度）应答 OKAY，并为随后的 <c>upload</c> 持有负载。</para>
        /// </summary>
        public Dictionary<string, byte[]> StagedReads { get; } = [];

        public bool IsConnected => true;

        public void Dispose()
        {
        }

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset() => _replies.Clear();

        public long Write(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (_dataExpected > 0)
            {
                _payload.AddRange(buffer[offset..(offset + count)]);
                if (_payload.Count >= _dataExpected)
                {
                    Downloads.Add([.. _payload]);
                    _payload.Clear();
                    _dataExpected = 0;
                    _replies.Enqueue("OKAY"u8.ToArray());
                }

                return count;
            }

            var command = Encoding.UTF8.GetString(buffer, offset, count);
            Commands.Add(command);
            _lastCommand = command;
            if (command.StartsWith("download:", StringComparison.Ordinal) &&
                long.TryParse(command["download:".Length..], NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out var size))
            {
                _dataExpected = size;
                _replies.Enqueue(Encoding.ASCII.GetBytes($"DATA{size:x8}"));
            }
            else if (command.StartsWith("oem read:", StringComparison.Ordinal) &&
                StagedReads.TryGetValue(command, out var stagedPayload))
            {
                _pendingUpload = stagedPayload;
                _replies.Enqueue(answers.TryGetValue(command, out var readAnswer)
                    ? Encoding.UTF8.GetBytes(readAnswer)
                    : Encoding.ASCII.GetBytes($"OKAY{stagedPayload.Length:x}"));
            }
            else if (command == "upload" && _pendingUpload is not null)
            {
                var payload = _pendingUpload;
                _pendingUpload = null;
                _replies.Enqueue(Encoding.ASCII.GetBytes($"DATA{payload.Length:x8}"));
                _replies.Enqueue(payload);
                _replies.Enqueue("OKAY"u8.ToArray());
            }
            else if (answers.TryGetValue(command, out var answer))
            {
                _replies.Enqueue(Encoding.UTF8.GetBytes(answer));
            }
            else if (command.StartsWith("getvar:partition-size:", StringComparison.Ordinal))
            {
                _replies.Enqueue("OKAY0x0000000000100000"u8.ToArray());
            }
            else if (command.StartsWith("oem read:", StringComparison.Ordinal))
            {
                _replies.Enqueue("OKAY00000000"u8.ToArray());
            }
            else
            {
                _replies.Enqueue(Encoding.UTF8.GetBytes($"FAILno scripted answer for '{command}'"));
            }

            return count;
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (_replies.Count == 0)
            {
                return 0;
            }

            var reply = _replies.Dequeue();
            if (_lastCommand is { } command)
            {
                ResponseTimeouts.Add((command, timeoutMs));
                _lastCommand = null;
            }

            reply.CopyTo(buffer, offset);
            return reply.Length;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken cancellationToken = default) =>
            Task.FromResult(Read(buffer, offset, count, timeoutMs));

        public Task<long> WriteAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken cancellationToken = default) =>
            Task.FromResult(Write(buffer, offset, count, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }
}