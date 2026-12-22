using UotanStudio.Core.IO;

namespace UotanStudio.WindowsImage.Boot;

/// <summary>
/// Backs up an offline BCD hive before edits and restores it when the session is not committed.
/// <para>在编辑前备份离线 BCD hive，会话未提交时恢复该备份。</para>
/// </summary>
/// <remarks>
/// The backup is created beside the hive so the restore uses a same-volume atomic replace. A process crash leaves the
/// backup file in place; call <see cref="Recover"/> before the next edit to restore it. No Windows BCD API is used.
/// <para>备份创建在 hive 同目录，因此恢复使用同卷原子替换。进程崩溃会留下备份文件；下次编辑前应调用 <see cref="Recover"/>
/// 完成恢复。实现不调用 Windows BCD API。</para>
/// </remarks>
public sealed class BcdEditSession : IDisposable
{
    private const string BackupSuffix = ".cbs-bak";
    private readonly string _bcdPath;
    private readonly string _backupPath;
    private readonly OfflineRegistryHive _hive;
    private bool _committed;
    private bool _disposed;
    private bool _failed;
    private bool _restored;

    private BcdEditSession(string bcdPath, string backupPath, OfflineRegistryHive hive)
    {
        _bcdPath = bcdPath;
        _backupPath = backupPath;
        _hive = hive;
    }

    /// <summary>Creates a session, ensures the hive exists and writes a sibling backup. <para>创建会话，确保 hive 存在并写入同目录备份。</para></summary>
    /// <param name="bcdPath">The BCD hive path. <para>BCD hive 路径。</para></param>
    /// <returns>A session whose edits are rolled back unless committed. <para>未提交即回滚编辑的会话。</para></returns>
    /// <exception cref="ArgumentException">The path is empty. <para>路径为空。</para></exception>
    public static BcdEditSession Begin(string bcdPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bcdPath);
        var full = Path.GetFullPath(bcdPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (!File.Exists(full))
        {
            using var created = OfflineRegistryHive.Open(full, writable: true);
        }

        var backup = full + BackupSuffix;
        try
        {
            AtomicCopyFile(full, backup);
            var hive = OfflineRegistryHive.Open(full, writable: true);
            return new BcdEditSession(full, backup, hive);
        }
        catch
        {
            File.Delete(backup);
            throw;
        }
    }

    /// <summary>Creates a typed editor bound to this session's hive. <para>创建绑定到本会话 hive 的类型化编辑器。</para></summary>
    /// <returns>An editor whose writes are protected by this session. <para>写入受本会话保护的编辑器。</para></returns>
    public OfflineBcdEditor CreateEditor() => new(_hive, _bcdPath);

    /// <summary>
    /// Applies a raw action to the session hive, restoring the backup immediately if it throws.
    /// <para>对会话 hive 应用一个原始操作；操作抛异常时立即恢复备份。</para>
    /// </summary>
    /// <param name="action">The action to apply. <para>要应用的操作。</para></param>
    /// <exception cref="ArgumentNullException">The action is <see langword="null"/>. <para>操作为 <see langword="null"/>。</para></exception>
    /// <exception cref="Exception">The original exception from <paramref name="action"/> is rethrown after the hive is restored.
    /// <para>恢复 hive 后重新抛出 <paramref name="action"/> 的原始异常。</para></exception>
    public void Apply(Action<OfflineRegistryHive> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            action(_hive);
        }
        catch
        {
            _failed = true;
            RestoreFromBackup();
            throw;
        }
    }

    /// <summary>Flushes the hive and discards the backup. <para>刷新 hive 并丢弃备份。</para></summary>
    /// <exception cref="InvalidOperationException">A previous action failed, so the session cannot be committed.
    /// <para>先前的操作失败，会话无法提交。</para></exception>
    public void Commit()
    {
        if (_failed)
        {
            throw new InvalidOperationException("A failed BCD edit session cannot be committed.");
        }

        if (_committed || _disposed)
        {
            return;
        }

        _hive.Dispose();
        File.Delete(_backupPath);
        _committed = true;
    }

    /// <summary>Restores the hive from its backup when the session was not committed. <para>会话未提交时从备份恢复 hive。</para></summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_committed)
        {
            RestoreFromBackup();
        }
    }

    /// <summary>Restores a hive from a leftover backup after an interrupted session. <para>会话中断后从残留备份恢复 hive。</para></summary>
    /// <param name="bcdPath">The BCD hive path. <para>BCD hive 路径。</para></param>
    /// <returns><see langword="true"/> when a backup was found and restored. <para>找到并恢复备份时为 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentException">The path is empty. <para>路径为空。</para></exception>
    public static bool Recover(string bcdPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bcdPath);
        var full = Path.GetFullPath(bcdPath);
        var backup = full + BackupSuffix;
        if (!File.Exists(backup))
        {
            return false;
        }

        AtomicCopyFile(backup, full);
        File.Delete(backup);
        return true;
    }

    private void RestoreFromBackup()
    {
        if (_restored || _committed)
        {
            return;
        }

        _restored = true;
        _hive.Dispose();
        if (File.Exists(_backupPath))
        {
            AtomicCopyFile(_backupPath, _bcdPath);
            File.Delete(_backupPath);
        }
    }

    private static void AtomicCopyFile(string source, string destination)
    {
        var temporary = destination + ".cbs-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }

            AtomicPublish.Publish(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}