using DiscUtils.Registry;

namespace UotanStudio.WindowsImage.Boot;

/// <summary>Edits an offline Windows registry hive through managed DiscUtils APIs. <para>通过托管 DiscUtils API 编辑离线 Windows 注册表 hive。</para></summary>
public sealed class OfflineRegistryHive : IDisposable
{
    private readonly RegistryHive _hive;
    private bool _disposed;

    private OfflineRegistryHive(RegistryHive hive) => _hive = hive;

    /// <summary>Opens a hive file for read-only or read/write access. <para>以只读或读写方式打开 hive 文件。</para></summary>
    /// <param name="path">The hive path. <para>hive 文件路径。</para></param>
    /// <param name="writable">A value indicating whether edits are allowed. <para>是否允许修改。</para></param>
    /// <returns>An offline hive editor. <para>离线 hive 编辑器。</para></returns>
    public static OfflineRegistryHive Open(string path, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (writable && !File.Exists(path)) { return new OfflineRegistryHive(RegistryHive.Create(path)); }
        return new OfflineRegistryHive(new RegistryHive(path, writable ? FileAccess.ReadWrite : FileAccess.Read));
    }

    /// <summary>Gets the root key. <para>获取根键。</para></summary>
    public OfflineRegistryKey Root => new(_hive.Root);

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed) { _disposed = true; _hive.Dispose(); }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

/// <summary>Provides bounded key/value operations over an offline registry key. <para>提供离线注册表键的有界键值操作。</para></summary>
public sealed class OfflineRegistryKey : IDisposable
{
    private readonly RegistryKey _key;
    internal OfflineRegistryKey(RegistryKey key) => _key = key;

    /// <summary>Gets the key name. <para>获取键名。</para></summary>
    public string Name => _key.Name;
    /// <summary>Lists child key names. <para>列出子键名。</para></summary>
    public IReadOnlyList<string> SubKeyNames => _key.GetSubKeyNames().ToArray();
    /// <summary>Lists value names. <para>列出值名。</para></summary>
    public IReadOnlyList<string> ValueNames => _key.GetValueNames().ToArray();
    /// <summary>Gets a child key. <para>获取子键。</para></summary>
    public OfflineRegistryKey? OpenSubKey(string name) => _key.OpenSubKey(name) is { } child ? new(child) : null;
    /// <summary>Creates or opens a child key. <para>创建或打开子键。</para></summary>
    public OfflineRegistryKey CreateSubKey(string name) => new(_key.CreateSubKey(name));
    /// <summary>Gets a value. <para>获取值。</para></summary>
    public object? GetValue(string name) => _key.GetValue(name);
    /// <summary>Gets the registry type of a named value. <para>获取命名值的注册表类型。</para></summary>
    public RegistryValueType GetValueType(string name) => _key.GetValueType(name);
    /// <summary>Sets a value with an explicit registry type. <para>按显式注册表类型设置值。</para></summary>
    public void SetValue(string name, object value, RegistryValueType type = RegistryValueType.String) => _key.SetValue(name, value, type);
    /// <summary>Deletes a value. <para>删除值。</para></summary>
    public void DeleteValue(string name) => _key.DeleteValue(name, throwOnMissingValue: false);
    /// <summary>Deletes a child key tree. <para>删除子键树。</para></summary>
    public void DeleteSubKeyTree(string name) => _key.DeleteSubKeyTree(name);

    /// <inheritdoc />
    public void Dispose() { }
}
