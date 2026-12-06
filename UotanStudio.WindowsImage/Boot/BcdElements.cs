using System.Buffers.Binary;

namespace UotanStudio.WindowsImage.Boot;

/// <summary>
/// Well-known BCD object and element identifiers from the Windows BCD element type tables.
/// <para>来自 Windows BCD 元素类型表的已知 BCD 对象与元素标识符。</para>
/// </summary>
/// <remarks>
/// Identifiers are kept as strings so they can be used directly as registry subkey names in an offline hive.
/// <para>标识符以字符串保存，以便直接作为离线 hive 中的注册表子键名使用。</para>
/// </remarks>
public static class BcdElements
{
    /// <summary>The Windows Boot Manager object. <para>Windows 启动管理器对象。</para></summary>
    public const string BootManagerObject = "{9DEA862C-5CDD-4E70-ACC1-F32B344D4795}";
    /// <summary>The firmware boot manager object. <para>固件启动管理器对象。</para></summary>
    public const string FirmwareBootManagerObject = "{A5A30FA2-3D06-4E9F-B5F4-A01DF9D1FCBA}";
    /// <summary>The Windows memory tester object. <para>Windows 内存测试程序对象。</para></summary>
    public const string MemoryTesterObject = "{B2721D73-1DB4-4C62-BF78-C548A880142D}";
    /// <summary>The Windows resume application object. <para>Windows 恢复应用程序对象。</para></summary>
    public const string ResumeApplicationObject = "{147AA509-0358-4473-B83B-D950DDA00615}";
    /// <summary>The legacy NTLDR object. <para>旧版 NTLDR 对象。</para></summary>
    public const string LegacyNtldrObject = "{466F5A88-0AF2-4F76-9038-095B170DC21C}";

    /// <summary>Boot manager display order object list (0x24000001). <para>启动管理器显示顺序对象列表（0x24000001）。</para></summary>
    public const string DisplayOrder = "24000001";
    /// <summary>Boot manager one-shot boot sequence object list (0x24000002). <para>启动管理器一次性启动序列对象列表（0x24000002）。</para></summary>
    public const string BootSequence = "24000002";
    /// <summary>Boot manager default object reference (0x23000003). <para>启动管理器默认对象引用（0x23000003）。</para></summary>
    public const string DefaultObject = "23000003";
    /// <summary>Boot manager timeout integer (0x25000004). <para>启动管理器超时整数（0x25000004）。</para></summary>
    public const string Timeout = "25000004";
    /// <summary>Boot manager tools display order object list (0x24000010). <para>启动管理器工具显示顺序对象列表（0x24000010）。</para></summary>
    public const string ToolsDisplayOrder = "24000010";

    /// <summary>Library application device element (0x11000001). <para>库应用程序设备元素（0x11000001）。</para></summary>
    public const string ApplicationDevice = "11000001";
    /// <summary>Library application path element (0x12000002). <para>库应用程序路径元素（0x12000002）。</para></summary>
    public const string ApplicationPath = "12000002";
    /// <summary>Library description element (0x12000004). <para>库描述元素（0x12000004）。</para></summary>
    public const string Description = "12000004";
    /// <summary>Library preferred locale element (0x12000005). <para>库首选区域设置元素（0x12000005）。</para></summary>
    public const string PreferredLocale = "12000005";
    /// <summary>Library inherited objects object list (0x14000006). <para>库继承对象列表（0x14000006）。</para></summary>
    public const string InheritedObjects = "14000006";
    /// <summary>OS loader system root element (0x22000002). <para>OS 加载器系统根目录元素（0x22000002）。</para></summary>
    public const string SystemRoot = "22000002";
}

/// <summary>Holds typed values read from one BCD application object. <para>保存从一个 BCD 应用程序对象读取的类型化值。</para></summary>
public sealed record BcdApplicationObject
{
    /// <summary>Gets the object identifier. <para>获取对象标识符。</para></summary>
    public required Guid ObjectId { get; init; }
    /// <summary>Gets the display description, if present. <para>获取显示描述；不存在时为 <see langword="null"/>。</para></summary>
    public string? Description { get; init; }
    /// <summary>Gets the application path, if present. <para>获取应用程序路径；不存在时为 <see langword="null"/>。</para></summary>
    public string? ApplicationPath { get; init; }
    /// <summary>Gets the preferred locale, if present. <para>获取首选区域设置；不存在时为 <see langword="null"/>。</para></summary>
    public string? PreferredLocale { get; init; }
    /// <summary>Gets the system root, if present. <para>获取系统根目录；不存在时为 <see langword="null"/>。</para></summary>
    public string? SystemRoot { get; init; }
}

internal static class BcdObjectListCodec
{
    private const int MaximumObjects = 1024;

    internal static byte[] Encode(IReadOnlyList<Guid> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        if (objects.Count > MaximumObjects)
        {
            throw new ArgumentOutOfRangeException(nameof(objects), "A BCD object list cannot hold more than 1024 entries.");
        }

        var result = new byte[sizeof(int) + (objects.Count * 16)];
        BinaryPrimitives.WriteInt32LittleEndian(result, objects.Count);
        for (var i = 0; i < objects.Count; i++)
        {
            objects[i].TryWriteBytes(result.AsSpan(sizeof(int) + (i * 16), 16));
        }

        return result;
    }

    internal static IReadOnlyList<Guid> Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < sizeof(int))
        {
            throw new InvalidDataException("A BCD object list is too short.");
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count is < 0 or > MaximumObjects || data.Length != sizeof(int) + (count * 16))
        {
            throw new InvalidDataException("A BCD object list has an invalid length.");
        }

        var result = new Guid[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = new Guid(data.AsSpan(sizeof(int) + (i * 16), 16));
        }

        return result;
    }
}

internal static class BcdObjectReferenceCodec
{
    internal static byte[] Encode(Guid objectId)
    {
        var result = new byte[16];
        objectId.TryWriteBytes(result);
        return result;
    }

    internal static Guid Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 16)
        {
            throw new InvalidDataException("A BCD object reference is too short.");
        }

        return new Guid(data.AsSpan(0, 16));
    }
}