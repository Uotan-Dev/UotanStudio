using System.Buffers.Binary;
using System.Text;
using DiscUtils.Registry;
using UotanStudio.Core.IO;
using UotanStudio.WindowsImage.Boot;

namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Defines the roots that bound every path touched by a CBS transaction. <para>定义 CBS 事务可触及路径的允许根目录。</para></summary>
/// <param name="ImageRoot">The offline Windows root. <para>离线 Windows 根目录。</para></param>
/// <param name="PackageRoot">The package payload root. <para>包负载根目录。</para></param>
/// <param name="HiveRoot">The root containing registry hive files. <para>包含注册表 hive 文件的根目录。</para></param>
public sealed record CbsTransactionRoots(string ImageRoot, string PackageRoot, string HiveRoot);

/// <summary>Describes the service values written by one CBS service configuration step. <para>描述一次 CBS 服务配置步骤写入的服务值。</para></summary>
public sealed record CbsServiceConfig
{
    /// <summary>Gets the service start type, or <see langword="null"/> to leave it unchanged. <para>获取服务启动类型；为 <see langword="null"/> 时保持不变。</para></summary>
    public int? Start { get; init; }
    /// <summary>Gets the service type, or <see langword="null"/> to leave it unchanged. <para>获取服务类型；为 <see langword="null"/> 时保持不变。</para></summary>
    public int? Type { get; init; }
    /// <summary>Gets the error control value, or <see langword="null"/> to leave it unchanged. <para>获取错误控制值；为 <see langword="null"/> 时保持不变。</para></summary>
    public int? ErrorControl { get; init; }
    /// <summary>Gets the service image path, or <see langword="null"/> to leave it unchanged. <para>获取服务映像路径；为 <see langword="null"/> 时保持不变。</para></summary>
    public string? ImagePath { get; init; }
}

/// <summary>Reports the outcome of replaying a persisted CBS transaction journal. <para>报告重放持久化 CBS 事务日志的结果。</para></summary>
public sealed record CbsRecoveryReport
{
    /// <summary>Gets the journal path that was inspected. <para>获取被检查的日志路径。</para></summary>
    public required string JournalPath { get; init; }
    /// <summary>Gets a value indicating whether an incomplete journal was present. <para>获取是否存在未完成日志。</para></summary>
    public required bool Found { get; init; }
    /// <summary>Gets the number of successfully undone steps. <para>获取成功撤销的步骤数。</para></summary>
    public int UndoneSteps { get; init; }
    /// <summary>Gets diagnostic messages for steps that could not be undone. <para>获取未能撤销的步骤的诊断消息。</para></summary>
    public IReadOnlyList<string> Errors { get; init; } = [];
}

/// <summary>
/// Runs file, registry value and service configuration edits as one bounded, persisted CBS transaction.
/// <para>将文件、注册表值与服务配置编辑作为一个有界且持久化的 CBS 事务执行。</para>
/// </summary>
/// <remarks>
/// Every mutation is preceded by a durable journal record describing how to undo it. A failure leaves the journal
/// on disk so <see cref="Recover"/> can replay the undo steps in reverse order. The implementation writes files and
/// registry values directly in managed code without invoking system services, deployment commands, platform APIs or
/// external tools; registry edits go through managed the managed filesystem implementation hive files.
/// <para>每次修改前都会持久化一条描述如何撤销的日志记录。失败会把日志留在磁盘上，以便 <see cref="Recover"/> 逆序重放
/// 撤销步骤。实现直接在托管代码中写入文件与注册表值，不调用系统服务、部署命令、平台 API 或外部工具；
/// 注册表编辑通过托管托管文件系统实现 hive 文件完成。</para>
/// </remarks>
public sealed class CbsOfflineTransaction : IDisposable
{
    private const int BufferSize = 1024 * 1024;
    private const long MaximumFileBytes = 512L * 1024 * 1024;
    private const string BackupSuffix = ".cbs-rollback-";

    private readonly string _journalPath;
    private readonly CbsTransactionRoots _roots;
    private readonly List<CbsJournalRecord> _records = [];
    private readonly List<string> _backups = [];
    private readonly List<string> _errors = [];
    private bool _begun;
    private bool _finished;
    private bool _disposed;

    /// <summary>Creates a transaction that persists its journal at the given path. <para>创建一个在指定路径持久化日志的事务。</para></summary>
    /// <param name="journalPath">The journal file path. <para>日志文件路径。</para></param>
    /// <param name="roots">The roots that bound all transaction paths. <para>约束事务所有路径的根目录。</para></param>
    /// <exception cref="ArgumentException">The journal path is empty. <para>日志路径为空。</para></exception>
    /// <exception cref="ArgumentNullException">The roots are <see langword="null"/>. <para>根目录为 <see langword="null"/>。</para></exception>
    public CbsOfflineTransaction(string journalPath, CbsTransactionRoots roots)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        ArgumentNullException.ThrowIfNull(roots);
        _journalPath = Path.GetFullPath(journalPath);
        _roots = new CbsTransactionRoots(
            Path.GetFullPath(roots.ImageRoot),
            Path.GetFullPath(roots.PackageRoot),
            Path.GetFullPath(roots.HiveRoot));
    }

    /// <summary>Gets the journal file path. <para>获取日志文件路径。</para></summary>
    public string JournalPath => _journalPath;
    /// <summary>Gets the number of recorded undo steps. <para>获取已记录的撤销步骤数。</para></summary>
    public int RecordCount => _records.Count;

    internal IReadOnlyList<CbsJournalRecord> Records => _records;

    /// <summary>Creates the journal file and starts recording undo steps. <para>创建日志文件并开始记录撤销步骤。</para></summary>
    /// <param name="description">A human readable description stored in the journal header. <para>保存在日志头中的可读描述。</para></param>
    /// <exception cref="InvalidOperationException">The transaction already began or finished. <para>事务已开始或已结束。</para></exception>
    public void Begin(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        EnsureActive();
        if (_begun)
        {
            throw new InvalidOperationException("The CBS transaction has already begun.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_journalPath)!);
        var roots = new[] { _roots.ImageRoot, _roots.PackageRoot, _roots.HiveRoot };
        using var stream = new FileStream(_journalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.WriteThrough);
        CbsJournal.WriteHeader(stream, new CbsJournalHeader(description, roots));
        stream.Flush(flushToDisk: true);
        _begun = true;
    }

    /// <summary>Copies a package payload file into the offline image atomically and records its undo data. <para>以原子方式把包负载文件复制到离线映像并记录撤销数据。</para></summary>
    /// <param name="sourceRelative">A path relative to the package root. <para>相对包根目录的路径。</para></param>
    /// <param name="destinationRelative">A path relative to the image root. <para>相对映像根目录的路径。</para></param>
    /// <param name="cancellationToken">A token that cancels the copy. <para>取消复制的令牌。</para></param>
    /// <returns>A task that completes when the copy is durable and journaled. <para>在复制完成并记录日志时完成的任务。</para></returns>
    /// <exception cref="InvalidDataException">A path escapes its root or the source is invalid. <para>路径越界或源文件无效。</para></exception>
    public async Task CopyFileAsync(string sourceRelative, string destinationRelative, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceRelative);
        ArgumentNullException.ThrowIfNull(destinationRelative);
        EnsureActive();
        EnsureBegun();
        var source = ResolveInside(_roots.PackageRoot, sourceRelative);
        var destination = ResolveInside(_roots.ImageRoot, destinationRelative);
        var sourceInfo = new FileInfo(source);
        if (!sourceInfo.Exists || sourceInfo.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("A CBS source file is missing or exceeds the size limit.");
        }

        string? backup = null;
        if (File.Exists(destination))
        {
            backup = destination + BackupSuffix + Guid.NewGuid().ToString("N");
            ValidateInside(_roots.ImageRoot, backup);
            AtomicCopyFile(destination, backup);
        }

        var record = new CbsJournalRecord(CbsJournalRecordKind.FileCopy, destination, backup, null, 0, null, backup is not null);
        AppendRecord(record);
        if (backup is not null)
        {
            _backups.Add(backup);
        }

        await AtomicCopyFileAsync(source, destination, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes one registry value in an offline hive and records its prior state. <para>向离线 hive 写入一个注册表值并记录其先前状态。</para></summary>
    /// <param name="hiveRelative">A hive path relative to the hive root or image root. <para>相对 hive 根目录或映像根目录的 hive 路径。</para></param>
    /// <param name="keyPath">A relative registry key path. <para>相对注册表键路径。</para></param>
    /// <param name="valueName">The value name. <para>值名称。</para></param>
    /// <param name="value">The value to write. <para>要写入的值。</para></param>
    /// <param name="type">The explicit registry value type. <para>显式注册表值类型。</para></param>
    /// <exception cref="InvalidDataException">A path escapes its root or the key path is invalid. <para>路径越界或键路径无效。</para></exception>
    /// <exception cref="NotSupportedException">The registry value type cannot be journaled in pure managed code. <para>该注册表值类型无法用纯托管代码记录。</para></exception>
    public void SetRegistryValue(string hiveRelative, string keyPath, string valueName, object value, RegistryValueType type)
    {
        ArgumentNullException.ThrowIfNull(value);
        EnsureActive();
        EnsureBegun();
        var hive = ResolveHiveInside(hiveRelative);
        ValidateKeyPath(keyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);
        AppendRegistryRecord(CbsJournalRecordKind.RegistryValue, hive, keyPath, valueName, value, type);
    }

    /// <summary>Writes the selected service values under ControlSet001 and records their prior state. <para>在 ControlSet001 下写入选定的服务值并记录其先前状态。</para></summary>
    /// <param name="hiveRelative">A hive path relative to the hive root or image root. <para>相对 hive 根目录或映像根目录的 hive 路径。</para></param>
    /// <param name="serviceName">The service key name. <para>服务键名。</para></param>
    /// <param name="config">The values to write. <para>要写入的值。</para></param>
    /// <exception cref="InvalidDataException">A path escapes its root or the service name is invalid. <para>路径越界或服务名无效。</para></exception>
    public void SetServiceConfig(string hiveRelative, string serviceName, CbsServiceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        EnsureActive();
        EnsureBegun();
        var hive = ResolveHiveInside(hiveRelative);
        ValidateSegment(serviceName, nameof(serviceName));
        var keyPath = string.Join('\\', "ControlSet001", "Services", serviceName);
        using (var probe = OfflineRegistryHive.Open(hive, writable: false))
        {
            using var existing = probe.Root.OpenSubKey(keyPath);
            if (existing is null)
            {
                var created = new CbsJournalRecord(CbsJournalRecordKind.ServiceKeyCreated, hive, keyPath, null, 0, null, true);
                AppendRecord(created);
            }
        }

        if (config.Start is { } start)
        {
            AppendRegistryRecord(CbsJournalRecordKind.ServiceValue, hive, keyPath, "Start", start, RegistryValueType.Dword);
        }

        if (config.Type is { } serviceType)
        {
            AppendRegistryRecord(CbsJournalRecordKind.ServiceValue, hive, keyPath, "Type", serviceType, RegistryValueType.Dword);
        }

        if (config.ErrorControl is { } errorControl)
        {
            AppendRegistryRecord(CbsJournalRecordKind.ServiceValue, hive, keyPath, "ErrorControl", errorControl, RegistryValueType.Dword);
        }

        if (config.ImagePath is { } imagePath)
        {
            AppendRegistryRecord(CbsJournalRecordKind.ServiceValue, hive, keyPath, "ImagePath", imagePath, RegistryValueType.String);
        }
    }

    /// <summary>Commits the transaction by discarding the journal and rollback backups. <para>通过丢弃日志与回滚备份来提交事务。</para></summary>
    /// <exception cref="InvalidOperationException">The transaction is not active or has not begun. <para>事务未处于活动状态或尚未开始。</para></exception>
    public void Commit()
    {
        EnsureActive();
        EnsureBegun();
        File.Delete(_journalPath);
        foreach (var backup in _backups)
        {
            File.Delete(backup);
        }

        _backups.Clear();
        _records.Clear();
        _finished = true;
    }

    /// <summary>Undoes every recorded step in reverse order and removes the journal. <para>逆序撤销所有已记录步骤并删除日志。</para></summary>
    /// <exception cref="InvalidOperationException">Undo completed with one or more errors. <para>撤销完成时存在一个或多个错误。</para></exception>
    public void Rollback()
    {
        EnsureActive();
        EnsureBegun();
        for (var i = _records.Count - 1; i >= 0; i--)
        {
            try
            {
                UndoRecord(_records[i]);
            }
            catch (Exception exception)
            {
                _errors.Add("Step " + i.ToString() + ": " + exception.Message);
            }
        }

        if (_errors.Count == 0)
        {
            File.Delete(_journalPath);
            foreach (var backup in _backups)
            {
                File.Delete(backup);
            }
        }

        _backups.Clear();
        _records.Clear();
        _finished = true;
        if (_errors.Count > 0)
        {
            throw new InvalidOperationException("CBS rollback completed with errors: " + string.Join("; ", _errors));
        }
    }

    /// <summary>
    /// Replays undo steps from an incomplete journal and validates every recorded path against the supplied roots.
    /// <para>重放未完成日志中的撤销步骤，并根据提供的根目录校验每条记录路径。</para>
    /// </summary>
    /// <param name="journalPath">The journal file path. <para>日志文件路径。</para></param>
    /// <param name="roots">The roots that bound every recorded path. <para>约束每条记录路径的根目录。</para></param>
    /// <returns>A report describing the recovery result. <para>描述恢复结果的报告。</para></returns>
    /// <exception cref="ArgumentException">The journal path is empty. <para>日志路径为空。</para></exception>
    /// <exception cref="ArgumentNullException">The roots are <see langword="null"/>. <para>根目录为 <see langword="null"/>。</para></exception>
    public static CbsRecoveryReport Recover(string journalPath, CbsTransactionRoots roots)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        ArgumentNullException.ThrowIfNull(roots);
        var fullJournal = Path.GetFullPath(journalPath);
        if (!File.Exists(fullJournal))
        {
            return new CbsRecoveryReport { JournalPath = fullJournal, Found = false };
        }

        var errors = new List<string>();
        var undone = 0;
        try
        {
            CbsJournalHeader header;
            List<CbsJournalRecord> records;
            using (var stream = new FileStream(fullJournal, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                (header, records) = CbsJournal.Read(stream);
            }

            var expected = new[] { Path.GetFullPath(roots.ImageRoot), Path.GetFullPath(roots.PackageRoot), Path.GetFullPath(roots.HiveRoot) };
            ValidateJournalRoots(header, expected);
            for (var i = records.Count - 1; i >= 0; i--)
            {
                var record = records[i];
                try
                {
                    ValidateRecordedPath(record, expected);
                    UndoRecord(record);
                    undone++;
                }
                catch (Exception exception)
                {
                    errors.Add("Step " + i.ToString() + ": " + exception.Message);
                }
            }

            if (errors.Count == 0)
            {
                File.Delete(fullJournal);
            }
        }
        catch (Exception exception)
        {
            errors.Add("Journal: " + exception.Message);
        }

        return new CbsRecoveryReport { JournalPath = fullJournal, Found = true, UndoneSteps = undone, Errors = errors };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_begun && !_finished)
        {
            try
            {
                Rollback();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void AppendRegistryRecord(CbsJournalRecordKind kind, string hive, string keyPath, string valueName, object value, RegistryValueType type)
    {
        var prior = CaptureRegistryValue(hive, keyPath, valueName);
        var record = new CbsJournalRecord(kind, hive, keyPath, valueName, (int)prior.Type, prior.Data, prior.Existed);
        AppendRecord(record);
        ApplyRegistryValue(hive, keyPath, valueName, value, type);
    }

    private void AppendRecord(CbsJournalRecord record)
    {
        using var stream = new FileStream(_journalPath, FileMode.Append, FileAccess.Write, FileShare.None, BufferSize, FileOptions.WriteThrough);
        CbsJournal.WriteRecord(stream, record);
        stream.Flush(flushToDisk: true);
        _records.Add(record);
    }

    private void EnsureActive()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
        {
            throw new InvalidOperationException("The CBS transaction has already finished.");
        }
    }

    private void EnsureBegun()
    {
        if (!_begun)
        {
            throw new InvalidOperationException("The CBS transaction has not begun.");
        }
    }

    private static (bool Existed, RegistryValueType Type, byte[]? Data) CaptureRegistryValue(string hivePath, string keyPath, string valueName)
    {
        using var hive = OfflineRegistryHive.Open(hivePath, writable: false);
        using var key = hive.Root.OpenSubKey(keyPath);
        if (key is null || !key.ValueNames.Contains(valueName, StringComparer.OrdinalIgnoreCase))
        {
            return (false, RegistryValueType.None, null);
        }

        var type = key.GetValueType(valueName);
        return (true, type, EncodeRegistryValue(key.GetValue(valueName), type));
    }

    private static void ApplyRegistryValue(string hivePath, string keyPath, string valueName, object value, RegistryValueType type)
    {
        using var hive = OfflineRegistryHive.Open(hivePath, writable: true);
        using var key = hive.Root.CreateSubKey(keyPath);
        key.SetValue(valueName, value, type);
    }

    private static void UndoRecord(CbsJournalRecord record)
    {
        switch (record.Kind)
        {
            case CbsJournalRecordKind.FileCopy:
                UndoFileCopy(record);
                break;
            case CbsJournalRecordKind.RegistryValue:
            case CbsJournalRecordKind.ServiceValue:
                UndoRegistryValue(record);
                break;
            case CbsJournalRecordKind.ServiceKeyCreated:
                UndoKeyCreation(record);
                break;
            default:
                throw new InvalidDataException("A CBS journal record kind is unknown.");
        }
    }

    private static void UndoFileCopy(CbsJournalRecord record)
    {
        if (record.KeyOrBackup is { } backup)
        {
            if (File.Exists(backup))
            {
                AtomicCopyFile(backup, record.Path);
                File.Delete(backup);
            }

            return;
        }

        if (File.Exists(record.Path))
        {
            File.Delete(record.Path);
        }
    }

    private static void UndoRegistryValue(CbsJournalRecord record)
    {
        using var hive = OfflineRegistryHive.Open(record.Path, writable: true);
        using var key = hive.Root.OpenSubKey(record.KeyOrBackup!);
        if (key is null)
        {
            return;
        }

        if (record.Existed && record.Data is not null)
        {
            var type = (RegistryValueType)record.ValueType;
            key.SetValue(record.ValueName!, DecodeRegistryValue(record.Data, type), type);
        }
        else
        {
            key.DeleteValue(record.ValueName!);
        }
    }

    private static void UndoKeyCreation(CbsJournalRecord record)
    {
        using var hive = OfflineRegistryHive.Open(record.Path, writable: true);
        var segments = record.KeyOrBackup!.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return;
        }

        var parent = hive.Root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var child = parent.OpenSubKey(segments[i]);
            if (child is null)
            {
                return;
            }

            parent = child;
        }

        parent.DeleteSubKeyTree(segments[^1]);
    }

    private static byte[] EncodeRegistryValue(object? value, RegistryValueType type)
    {
        byte[] bytes = type switch
        {
            RegistryValueType.String or RegistryValueType.ExpandString => Encoding.UTF8.GetBytes((string)value!),
            RegistryValueType.MultiString => Encoding.UTF8.GetBytes(string.Join("\0", (string[])value!)),
            RegistryValueType.Binary => (byte[])value!,
            RegistryValueType.Dword or RegistryValueType.DwordBigEndian => EncodeInt32((int)value!),
            RegistryValueType.Qword => EncodeInt64((long)value!),
            _ => throw new NotSupportedException("CBS rollback cannot journal registry value type " + type + " in pure managed code."),
        };
        if (bytes.Length > CbsBinaryIo.MaximumBlobBytes)
        {
            throw new NotSupportedException("CBS rollback cannot journal a registry value larger than 4 MiB.");
        }

        return bytes;
    }

    private static object DecodeRegistryValue(byte[] data, RegistryValueType type)
    {
        return type switch
        {
            RegistryValueType.String or RegistryValueType.ExpandString => Encoding.UTF8.GetString(data),
            RegistryValueType.MultiString => Encoding.UTF8.GetString(data).Split('\0'),
            RegistryValueType.Binary => data,
            RegistryValueType.Dword or RegistryValueType.DwordBigEndian => DecodeInt32(data),
            RegistryValueType.Qword => DecodeInt64(data),
            _ => throw new NotSupportedException("CBS rollback cannot restore registry value type " + type + " in pure managed code."),
        };
    }

    private static int DecodeInt32(byte[] data)
    {
        if (data.Length < sizeof(int))
        {
            throw new InvalidDataException("A journaled DWord registry value is too short.");
        }

        return BinaryPrimitives.ReadInt32LittleEndian(data);
    }

    private static long DecodeInt64(byte[] data)
    {
        if (data.Length < sizeof(long))
        {
            throw new InvalidDataException("A journaled QWord registry value is too short.");
        }

        return BinaryPrimitives.ReadInt64LittleEndian(data);
    }

    private static byte[] EncodeInt32(int value)
    {
        var bytes = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] EncodeInt64(long value)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        return bytes;
    }

    private static async Task AtomicCopyFileAsync(string source, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".cbs-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, BufferSize, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            AtomicPublish.Publish(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void AtomicCopyFile(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".cbs-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
            {
                input.CopyTo(output, BufferSize);
                output.Flush(flushToDisk: true);
            }

            AtomicPublish.Publish(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string ResolveHiveInside(string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);
        var candidate = relative.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(candidate))
        {
            throw new InvalidDataException("The CBS hive path must be relative to a root.");
        }

        var fromHiveRoot = Path.GetFullPath(candidate, _roots.HiveRoot);
        if (IsInside(_roots.HiveRoot, fromHiveRoot))
        {
            return fromHiveRoot;
        }

        var fromImageRoot = Path.GetFullPath(candidate, _roots.ImageRoot);
        if (IsInside(_roots.ImageRoot, fromImageRoot))
        {
            return fromImageRoot;
        }

        throw new InvalidDataException("The CBS hive path escapes its roots.");
    }

    private static string ResolveInside(string root, string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);
        var candidate = relative.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(candidate))
        {
            throw new InvalidDataException("The CBS path must be relative to its root.");
        }

        var full = Path.GetFullPath(candidate, root);
        ValidateInside(root, full);
        return full;
    }

    private static void ValidateJournalRoots(CbsJournalHeader header, IReadOnlyList<string> expected)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var root in header.Roots)
        {
            if (!expected.Any(item => string.Equals(item, root, comparison)))
            {
                throw new InvalidDataException("A CBS journal root is not among the permitted roots.");
            }
        }
    }

    private static void ValidateRecordedPath(CbsJournalRecord record, IReadOnlyList<string> roots)
    {
        if (!Path.IsPathFullyQualified(record.Path))
        {
            throw new InvalidDataException("A CBS journal path is not absolute.");
        }

        if (!roots.Any(root => IsInside(root, record.Path)))
        {
            throw new InvalidDataException("A CBS journal path escapes the permitted roots.");
        }

        if (record.Kind == CbsJournalRecordKind.FileCopy && record.KeyOrBackup is { } backup)
        {
            if (!Path.IsPathFullyQualified(backup) || !roots.Any(root => IsInside(root, backup)))
            {
                throw new InvalidDataException("A CBS journal backup path escapes the permitted roots.");
            }
        }

        if (record.Kind is CbsJournalRecordKind.RegistryValue or CbsJournalRecordKind.ServiceValue or CbsJournalRecordKind.ServiceKeyCreated)
        {
            ValidateKeyPath(record.KeyOrBackup!);
            if (record.Kind != CbsJournalRecordKind.ServiceKeyCreated)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(record.ValueName);
            }
        }
    }

    private static void ValidateKeyPath(string keyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        if (keyPath.Length > 4096 || Path.IsPathRooted(keyPath))
        {
            throw new InvalidDataException("The CBS registry key path is invalid.");
        }

        foreach (var segment in keyPath.Split('\\'))
        {
            ValidateSegment(segment, "keyPath");
        }
    }

    private static void ValidateSegment(string segment, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment is "." or ".." || segment.Contains('/') || segment.Contains('\\'))
        {
            throw new InvalidDataException("The CBS path segment " + parameterName + " is invalid.");
        }
    }

    private static void ValidateInside(string root, string full)
    {
        if (!IsInside(root, full))
        {
            throw new InvalidDataException("The CBS path escapes its root.");
        }
    }

    private static bool IsInside(string root, string full)
    {
        var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.StartsWith(prefix, comparison);
    }
}