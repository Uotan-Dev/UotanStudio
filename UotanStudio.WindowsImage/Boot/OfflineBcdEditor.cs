namespace UotanStudio.WindowsImage.Boot;

/// <summary>Edits selected offline BCD elements through a managed hive. <para>通过托管 hive 编辑选定的离线 BCD 元素。</para></summary>
public sealed class OfflineBcdEditor
{
    private static readonly Guid BootManagerObject = new("9DEA862C-5CDD-4E70-ACC1-F32B344D4795");
    private const string TimeoutElement = "25000004";
    private readonly string _bcdPath;

    /// <summary>Creates an editor for one BCD hive path. <para>为一个 BCD hive 路径创建编辑器。</para></summary>
    public OfflineBcdEditor(string bcdPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bcdPath);
        _bcdPath = Path.GetFullPath(bcdPath);
    }

    /// <summary>Sets the Windows Boot Manager timeout in seconds. <para>设置 Windows Boot Manager 超时时间（秒）。</para></summary>
    public void SetBootManagerTimeout(int seconds)
    {
        if (seconds is < 0 or > 86400) { throw new ArgumentOutOfRangeException(nameof(seconds)); }
        using var hive = OfflineRegistryHive.Open(_bcdPath, writable: true);
        var path = string.Join((char)92, "Objects", BootManagerObject.ToString("B").ToUpperInvariant(), "Elements", TimeoutElement);
        using var element = hive.Root.CreateSubKey(path);
        element.SetValue("Element", seconds, DiscUtils.Registry.RegistryValueType.Dword);
    }
}