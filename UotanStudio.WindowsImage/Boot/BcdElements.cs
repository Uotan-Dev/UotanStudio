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
    /// <summary>Library recovery sequence object list (0x14000008). <para>库恢复序列对象列表（0x14000008）。</para></summary>
    public const string RecoverySequence = "14000008";
    /// <summary>Library boot debugger enabled boolean (0x16000010). <para>库启动调试器启用布尔值（0x16000010）。</para></summary>
    public const string BootDebugEnabled = "16000010";
    /// <summary>Library EMS enabled boolean (0x16000020). <para>库 EMS 启用布尔值（0x16000020）。</para></summary>
    public const string EmsEnabled = "16000020";
    /// <summary>Library debugger type integer (0x15000011). <para>库调试器类型整数（0x15000011）。</para></summary>
    public const string DebuggerType = "15000011";
    /// <summary>Library load options string (0x12000030). <para>库加载选项字符串（0x12000030）。</para></summary>
    public const string LoadOptions = "12000030";
    /// <summary>OS loader device element (0x21000001). <para>OS 加载器设备元素（0x21000001）。</para></summary>
    public const string OsDevice = "21000001";
    /// <summary>OS loader system root element (0x22000002). <para>OS 加载器系统根目录元素（0x22000002）。</para></summary>
    public const string SystemRoot = "22000002";
    /// <summary>OS loader kernel path element (0x22000011). <para>OS 加载器内核路径元素（0x22000011）。</para></summary>
    public const string KernelPath = "22000011";
    /// <summary>OS loader HAL path element (0x22000012). <para>OS 加载器 HAL 路径元素（0x22000012）。</para></summary>
    public const string HalPath = "22000012";
    /// <summary>OS loader associated resume object reference (0x23000003). <para>OS 加载器关联恢复对象引用（0x23000003）。</para></summary>
    public const string AssociatedResumeObject = "23000003";

    /// <summary>Classifies a BCD object identifier against the well-known object GUIDs. <para>根据已知对象 GUID 分类 BCD 对象标识符。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The recognized object kind, or <see cref="BcdObjectKind.Unknown"/>. <para>识别出的对象类型，或 <see cref="BcdObjectKind.Unknown"/>。</para></returns>
    public static BcdObjectKind GetObjectKind(Guid objectId)
    {
        if (objectId == new Guid(BootManagerObject))
        {
            return BcdObjectKind.BootManager;
        }

        if (objectId == new Guid(FirmwareBootManagerObject))
        {
            return BcdObjectKind.FirmwareBootManager;
        }

        if (objectId == new Guid(MemoryTesterObject))
        {
            return BcdObjectKind.MemoryTester;
        }

        if (objectId == new Guid(ResumeApplicationObject))
        {
            return BcdObjectKind.ResumeApplication;
        }

        if (objectId == new Guid(LegacyNtldrObject))
        {
            return BcdObjectKind.LegacyNtldr;
        }

        return BcdObjectKind.Unknown;
    }

    /// <summary>Lists the BCD schema capabilities that are supported and explicitly unsupported. <para>列出受支持与明确不支持的 BCD 架构能力。</para></summary>
    /// <returns>English boundary descriptions. <para>英文边界描述。</para></returns>
    public static IReadOnlyList<string> DescribeBoundaries() =>
    [
        "Supported: object listing, boot manager lists, default object, timeout, typed string/integer/boolean/object-list elements and opaque device descriptors through managed hive values.",
        "Unsupported: custom action sequences, full debugger transport/bus/network parameter schemas and EMS port configuration beyond the boolean toggle.",
        "Unsupported: interpreting or formatting partition, ramdisk and file device descriptors; only opaque binary descriptors are preserved.",
        "Unsupported: native bcdedit/BCD APIs, full BCD binary hive layout validation and firmware-specific schema extensions.",
    ];
}

/// <summary>Classifies well-known BCD object identifiers. <para>分类已知 BCD 对象标识符。</para></summary>
public enum BcdObjectKind
{
    /// <summary>The Windows Boot Manager object. <para>Windows 启动管理器对象。</para></summary>
    BootManager,
    /// <summary>The firmware boot manager object. <para>固件启动管理器对象。</para></summary>
    FirmwareBootManager,
    /// <summary>The Windows memory tester object. <para>Windows 内存测试程序对象。</para></summary>
    MemoryTester,
    /// <summary>The Windows resume application object. <para>Windows 恢复应用程序对象。</para></summary>
    ResumeApplication,
    /// <summary>The legacy NTLDR object. <para>旧版 NTLDR 对象。</para></summary>
    LegacyNtldr,
    /// <summary>An object identifier outside the well-known set. <para>不在已知集合中的对象标识符。</para></summary>
    Unknown,
}

/// <summary>Describes one BCD object with its recognized kind. <para>描述一个 BCD 对象及其识别出的类型。</para></summary>
/// <param name="ObjectId">The object identifier. <para>对象标识符。</para></param>
/// <param name="Kind">The recognized object kind. <para>识别出的对象类型。</para></param>
public sealed record BcdObjectInfo(Guid ObjectId, BcdObjectKind Kind);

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
    /// <summary>Gets the opaque application device descriptor, if present. <para>获取不透明应用程序设备描述符；不存在时为 <see langword="null"/>。</para></summary>
    public byte[]? ApplicationDevice { get; init; }
    /// <summary>Gets the opaque OS device descriptor, if present. <para>获取不透明 OS 设备描述符；不存在时为 <see langword="null"/>。</para></summary>
    public byte[]? OsDevice { get; init; }
    /// <summary>Gets the load options string, if present. <para>获取加载选项字符串；不存在时为 <see langword="null"/>。</para></summary>
    public string? LoadOptions { get; init; }
    /// <summary>Gets the kernel path, if present. <para>获取内核路径；不存在时为 <see langword="null"/>。</para></summary>
    public string? KernelPath { get; init; }
    /// <summary>Gets the HAL path, if present. <para>获取 HAL 路径；不存在时为 <see langword="null"/>。</para></summary>
    public string? HalPath { get; init; }
    /// <summary>Gets the associated resume object, if present. <para>获取关联恢复对象；不存在时为 <see langword="null"/>。</para></summary>
    public Guid? AssociatedResumeObject { get; init; }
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