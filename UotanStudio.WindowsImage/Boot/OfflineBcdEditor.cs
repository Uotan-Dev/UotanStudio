using DiscUtils.Registry;

namespace UotanStudio.WindowsImage.Boot;

/// <summary>
/// Edits offline BCD objects and common elements through a managed registry hive.
/// <para>通过托管注册表 hive 编辑离线 BCD 对象与常用元素。</para>
/// </summary>
/// <remarks>
/// Every write is wrapped in a <see cref="BcdEditSession"/> that backs up the hive first and restores it if the
/// write fails. Object lists are encoded as a little-endian count followed by 16-byte GUIDs, object references
/// as a 16-byte GUID, and device descriptors are preserved as opaque bounded binary values.
/// <para>每次写入都由 <see cref="BcdEditSession"/> 包裹：先备份 hive，写入失败则恢复。对象列表编码为小端计数加
/// 16 字节 GUID 序列，对象引用编码为 16 字节 GUID，设备描述符作为有界不透明二进制值保留。</para>
/// </remarks>
public sealed class OfflineBcdEditor
{
    private const int MaximumDescriptorBytes = 4096;
    private const int MaximumStringBytes = 4096;

    private readonly string _bcdPath;
    private readonly OfflineRegistryHive? _sessionHive;

    /// <summary>Creates an editor for one BCD hive path. <para>为一个 BCD hive 路径创建编辑器。</para></summary>
    /// <param name="bcdPath">The BCD hive path. <para>BCD hive 路径。</para></param>
    /// <exception cref="ArgumentException">The path is empty. <para>路径为空。</para></exception>
    public OfflineBcdEditor(string bcdPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bcdPath);
        _bcdPath = Path.GetFullPath(bcdPath);
        _sessionHive = null;
    }

    internal OfflineBcdEditor(OfflineRegistryHive sessionHive, string bcdPath)
    {
        _sessionHive = sessionHive;
        _bcdPath = bcdPath;
    }

    /// <summary>Sets the Windows Boot Manager timeout in seconds. <para>设置 Windows Boot Manager 超时时间（秒）。</para></summary>
    /// <param name="seconds">The timeout in seconds, between 0 and 86400. <para>超时秒数，范围 0 到 86400。</para></param>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside the supported range. <para>值超出支持范围。</para></exception>
    public void SetBootManagerTimeout(int seconds)
    {
        if (seconds is < 0 or > 86400)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }

        Mutate(hive => WriteDword(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.Timeout), seconds));
    }

    /// <summary>Gets the Windows Boot Manager timeout, if present. <para>获取 Windows Boot Manager 超时时间；不存在时为 <see langword="null"/>。</para></summary>
    /// <returns>The timeout in seconds, or <see langword="null"/>. <para>超时秒数，或 <see langword="null"/>。</para></returns>
    public int? GetBootManagerTimeout() => Read(hive => ReadDword(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.Timeout)));

    /// <summary>Sets the one-shot boot sequence of the Windows Boot Manager. <para>设置 Windows Boot Manager 的一次性启动序列。</para></summary>
    /// <param name="objectIds">The object identifiers in boot order. <para>按启动顺序排列的对象标识符。</para></param>
    /// <exception cref="ArgumentNullException">The list is <see langword="null"/>. <para>列表为 <see langword="null"/>。</para></exception>
    public void SetBootSequence(IReadOnlyList<Guid> objectIds)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        ValidateObjectIds(objectIds);
        Mutate(hive => WriteBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.BootSequence), BcdObjectListCodec.Encode(objectIds)));
    }

    /// <summary>Gets the one-shot boot sequence of the Windows Boot Manager. <para>获取 Windows Boot Manager 的一次性启动序列。</para></summary>
    /// <returns>The object identifiers in boot order. <para>按启动顺序排列的对象标识符。</para></returns>
    public IReadOnlyList<Guid> GetBootSequence() =>
        Read(hive => ReadBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.BootSequence))) is { } data
            ? BcdObjectListCodec.Decode(data)
            : [];

    /// <summary>Sets the default boot object, or clears it when <paramref name="objectId"/> is <see langword="null"/>. <para>设置默认启动对象；<paramref name="objectId"/> 为 <see langword="null"/> 时清除。</para></summary>
    /// <param name="objectId">The default object identifier, or <see langword="null"/>. <para>默认对象标识符，或 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentException">The identifier is empty. <para>标识符为空。</para></exception>
    public void SetDefaultObject(Guid? objectId)
    {
        if (objectId == Guid.Empty)
        {
            throw new ArgumentException("A BCD object identifier cannot be empty.", nameof(objectId));
        }

        var path = ElementsPath(BcdElements.BootManagerObject, BcdElements.DefaultObject);
        Mutate(hive =>
        {
            if (objectId is { } value)
            {
                WriteBinary(hive, path, BcdObjectReferenceCodec.Encode(value));
            }
            else
            {
                DeleteElement(hive, path);
            }
        });
    }

    /// <summary>Gets the default boot object, if present. <para>获取默认启动对象；不存在时为 <see langword="null"/>。</para></summary>
    /// <returns>The default object identifier, or <see langword="null"/>. <para>默认对象标识符，或 <see langword="null"/>。</para></returns>
    public Guid? GetDefaultObject() =>
        Read(hive => ReadBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.DefaultObject))) is { } data
            ? BcdObjectReferenceCodec.Decode(data)
            : null;

    /// <summary>Sets the display order of the Windows Boot Manager. <para>设置 Windows Boot Manager 的显示顺序。</para></summary>
    /// <param name="objectIds">The object identifiers in display order. <para>按显示顺序排列的对象标识符。</para></param>
    /// <exception cref="ArgumentNullException">The list is <see langword="null"/>. <para>列表为 <see langword="null"/>。</para></exception>
    public void SetDisplayOrder(IReadOnlyList<Guid> objectIds)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        ValidateObjectIds(objectIds);
        Mutate(hive => WriteBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.DisplayOrder), BcdObjectListCodec.Encode(objectIds)));
    }

    /// <summary>Gets the display order of the Windows Boot Manager. <para>获取 Windows Boot Manager 的显示顺序。</para></summary>
    /// <returns>The object identifiers in display order. <para>按显示顺序排列的对象标识符。</para></returns>
    public IReadOnlyList<Guid> GetDisplayOrder() =>
        Read(hive => ReadBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.DisplayOrder))) is { } data
            ? BcdObjectListCodec.Decode(data)
            : [];

    /// <summary>Sets the tools display order of the Windows Boot Manager. <para>设置 Windows Boot Manager 的工具显示顺序。</para></summary>
    /// <param name="objectIds">The object identifiers in display order. <para>按显示顺序排列的对象标识符。</para></param>
    /// <exception cref="ArgumentNullException">The list is <see langword="null"/>. <para>列表为 <see langword="null"/>。</para></exception>
    public void SetToolsDisplayOrder(IReadOnlyList<Guid> objectIds)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        ValidateObjectIds(objectIds);
        Mutate(hive => WriteBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.ToolsDisplayOrder), BcdObjectListCodec.Encode(objectIds)));
    }

    /// <summary>Gets the tools display order of the Windows Boot Manager. <para>获取 Windows Boot Manager 的工具显示顺序。</para></summary>
    /// <returns>The object identifiers in display order. <para>按显示顺序排列的对象标识符。</para></returns>
    public IReadOnlyList<Guid> GetToolsDisplayOrder() =>
        Read(hive => ReadBinary(hive, ElementsPath(BcdElements.BootManagerObject, BcdElements.ToolsDisplayOrder))) is { } data
            ? BcdObjectListCodec.Decode(data)
            : [];

    /// <summary>Creates or replaces the typed elements of one application object. <para>创建或替换一个应用程序对象的类型化元素。</para></summary>
    /// <param name="objectId">The application object identifier. <para>应用程序对象标识符。</para></param>
    /// <param name="description">The display description. <para>显示描述。</para></param>
    /// <param name="applicationPath">The boot application path. <para>启动应用程序路径。</para></param>
    /// <param name="preferredLocale">The optional preferred locale. <para>可选的首选区域设置。</para></param>
    /// <param name="systemRoot">The optional system root. <para>可选的系统根目录。</para></param>
    /// <param name="applicationDevice">The optional opaque application device descriptor. <para>可选的不透明应用程序设备描述符。</para></param>
    /// <param name="osDevice">The optional opaque OS device descriptor. <para>可选的不透明 OS 设备描述符。</para></param>
    /// <exception cref="ArgumentException">An identifier or required string is empty. <para>标识符或必需字符串为空。</para></exception>
    public void CreateApplicationObject(
        Guid objectId,
        string description,
        string applicationPath,
        string? preferredLocale = null,
        string? systemRoot = null,
        byte[]? applicationDevice = null,
        byte[]? osDevice = null)
    {
        ValidateObjectId(objectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationPath);
        ValidateDescriptor(applicationDevice);
        ValidateDescriptor(osDevice);
        var objectGuid = FormatObjectId(objectId);
        Mutate(hive =>
        {
            WriteString(hive, ElementsPath(objectGuid, BcdElements.Description), description);
            WriteString(hive, ElementsPath(objectGuid, BcdElements.ApplicationPath), applicationPath);
            WriteStringOrDelete(hive, ElementsPath(objectGuid, BcdElements.PreferredLocale), preferredLocale);
            WriteStringOrDelete(hive, ElementsPath(objectGuid, BcdElements.SystemRoot), systemRoot);
            WriteBinaryOrDelete(hive, ElementsPath(objectGuid, BcdElements.ApplicationDevice), applicationDevice);
            WriteBinaryOrDelete(hive, ElementsPath(objectGuid, BcdElements.OsDevice), osDevice);
        });
    }

    /// <summary>Gets the typed elements of one application object, if the object exists. <para>获取一个应用程序对象的类型化元素；对象不存在时为 <see langword="null"/>。</para></summary>
    /// <param name="objectId">The application object identifier. <para>应用程序对象标识符。</para></param>
    /// <returns>The typed object, or <see langword="null"/>. <para>类型化对象，或 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException">The identifier is empty. <para>标识符为空。</para></exception>
    public BcdApplicationObject? GetApplicationObject(Guid objectId)
    {
        ValidateObjectId(objectId);
        return Read(hive =>
        {
            var objectGuid = FormatObjectId(objectId);
            using var objectKey = hive.Root.OpenSubKey(string.Join('\\', "Objects", objectGuid));
            if (objectKey is null)
            {
                return null;
            }

            return new BcdApplicationObject
            {
                ObjectId = objectId,
                Description = ReadString(hive, ElementsPath(objectGuid, BcdElements.Description)),
                ApplicationPath = ReadString(hive, ElementsPath(objectGuid, BcdElements.ApplicationPath)),
                PreferredLocale = ReadString(hive, ElementsPath(objectGuid, BcdElements.PreferredLocale)),
                SystemRoot = ReadString(hive, ElementsPath(objectGuid, BcdElements.SystemRoot)),
                ApplicationDevice = ReadBinary(hive, ElementsPath(objectGuid, BcdElements.ApplicationDevice)),
                OsDevice = ReadBinary(hive, ElementsPath(objectGuid, BcdElements.OsDevice)),
                LoadOptions = ReadString(hive, ElementsPath(objectGuid, BcdElements.LoadOptions)),
                KernelPath = ReadString(hive, ElementsPath(objectGuid, BcdElements.KernelPath)),
                HalPath = ReadString(hive, ElementsPath(objectGuid, BcdElements.HalPath)),
                AssociatedResumeObject = ReadObjectReference(hive, ElementsPath(objectGuid, BcdElements.AssociatedResumeObject)),
            };
        });
    }

    /// <summary>Sets or clears the description element of one object. <para>设置或清除一个对象的描述元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The description, or <see langword="null"/> to clear. <para>描述；为 <see langword="null"/> 时清除。</para></param>
    /// <exception cref="ArgumentException">The identifier is empty or the value is blank. <para>标识符为空或值空白。</para></exception>
    public void SetDescription(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.Description, value);

    /// <summary>Gets the description element of one object. <para>获取一个对象的描述元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The description, or <see langword="null"/>. <para>描述，或 <see langword="null"/>。</para></returns>
    public string? GetDescription(Guid objectId) => GetStringElement(objectId, BcdElements.Description);

    /// <summary>Sets or clears the application path element of one object. <para>设置或清除一个对象的应用程序路径元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The application path, or <see langword="null"/> to clear. <para>应用程序路径；为 <see langword="null"/> 时清除。</para></param>
    public void SetApplicationPath(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.ApplicationPath, value);

    /// <summary>Gets the application path element of one object. <para>获取一个对象的应用程序路径元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The application path, or <see langword="null"/>. <para>应用程序路径，或 <see langword="null"/>。</para></returns>
    public string? GetApplicationPath(Guid objectId) => GetStringElement(objectId, BcdElements.ApplicationPath);

    /// <summary>Sets or clears the preferred locale element of one object. <para>设置或清除一个对象的首选区域设置元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The locale, or <see langword="null"/> to clear. <para>区域设置；为 <see langword="null"/> 时清除。</para></param>
    public void SetPreferredLocale(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.PreferredLocale, value);

    /// <summary>Gets the preferred locale element of one object. <para>获取一个对象的首选区域设置元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The locale, or <see langword="null"/>. <para>区域设置，或 <see langword="null"/>。</para></returns>
    public string? GetPreferredLocale(Guid objectId) => GetStringElement(objectId, BcdElements.PreferredLocale);

    /// <summary>Sets or clears the system root element of one object. <para>设置或清除一个对象的系统根目录元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The system root, or <see langword="null"/> to clear. <para>系统根目录；为 <see langword="null"/> 时清除。</para></param>
    public void SetSystemRoot(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.SystemRoot, value);

    /// <summary>Gets the system root element of one object. <para>获取一个对象的系统根目录元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The system root, or <see langword="null"/>. <para>系统根目录，或 <see langword="null"/>。</para></returns>
    public string? GetSystemRoot(Guid objectId) => GetStringElement(objectId, BcdElements.SystemRoot);

    /// <summary>Sets or clears the load options element of one object. <para>设置或清除一个对象的加载选项元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The load options, or <see langword="null"/> to clear. <para>加载选项；为 <see langword="null"/> 时清除。</para></param>
    public void SetLoadOptions(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.LoadOptions, value);

    /// <summary>Gets the load options element of one object. <para>获取一个对象的加载选项元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The load options, or <see langword="null"/>. <para>加载选项，或 <see langword="null"/>。</para></returns>
    public string? GetLoadOptions(Guid objectId) => GetStringElement(objectId, BcdElements.LoadOptions);

    /// <summary>Sets or clears the kernel path element of one object. <para>设置或清除一个对象的内核路径元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The kernel path, or <see langword="null"/> to clear. <para>内核路径；为 <see langword="null"/> 时清除。</para></param>
    public void SetKernelPath(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.KernelPath, value);

    /// <summary>Gets the kernel path element of one object. <para>获取一个对象的内核路径元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The kernel path, or <see langword="null"/>. <para>内核路径，或 <see langword="null"/>。</para></returns>
    public string? GetKernelPath(Guid objectId) => GetStringElement(objectId, BcdElements.KernelPath);

    /// <summary>Sets or clears the HAL path element of one object. <para>设置或清除一个对象的 HAL 路径元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The HAL path, or <see langword="null"/> to clear. <para>HAL 路径；为 <see langword="null"/> 时清除。</para></param>
    public void SetHalPath(Guid objectId, string? value) => SetStringElement(objectId, BcdElements.HalPath, value);

    /// <summary>Gets the HAL path element of one object. <para>获取一个对象的 HAL 路径元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The HAL path, or <see langword="null"/>. <para>HAL 路径，或 <see langword="null"/>。</para></returns>
    public string? GetHalPath(Guid objectId) => GetStringElement(objectId, BcdElements.HalPath);

    /// <summary>Sets or clears the opaque application device descriptor. <para>设置或清除不透明应用程序设备描述符。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="descriptor">The opaque descriptor, or <see langword="null"/> to clear. <para>不透明描述符；为 <see langword="null"/> 时清除。</para></param>
    /// <exception cref="ArgumentException">The descriptor exceeds 4096 bytes. <para>描述符超过 4096 字节。</para></exception>
    public void SetApplicationDevice(Guid objectId, byte[]? descriptor) => SetDescriptorElement(objectId, BcdElements.ApplicationDevice, descriptor);

    /// <summary>Gets the opaque application device descriptor. <para>获取不透明应用程序设备描述符。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The descriptor, or <see langword="null"/>. <para>描述符，或 <see langword="null"/>。</para></returns>
    public byte[]? GetApplicationDevice(Guid objectId) => GetBinaryElement(objectId, BcdElements.ApplicationDevice);

    /// <summary>Sets or clears the opaque OS device descriptor. <para>设置或清除不透明 OS 设备描述符。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="descriptor">The opaque descriptor, or <see langword="null"/> to clear. <para>不透明描述符；为 <see langword="null"/> 时清除。</para></param>
    public void SetOsDevice(Guid objectId, byte[]? descriptor) => SetDescriptorElement(objectId, BcdElements.OsDevice, descriptor);

    /// <summary>Gets the opaque OS device descriptor. <para>获取不透明 OS 设备描述符。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The descriptor, or <see langword="null"/>. <para>描述符，或 <see langword="null"/>。</para></returns>
    public byte[]? GetOsDevice(Guid objectId) => GetBinaryElement(objectId, BcdElements.OsDevice);

    /// <summary>Sets or clears inherited object references. <para>设置或清除继承对象引用。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="objectIds">The inherited identifiers, or <see langword="null"/> to clear. <para>继承的标识符；为 <see langword="null"/> 时清除。</para></param>
    public void SetInheritedObjects(Guid objectId, IReadOnlyList<Guid>? objectIds) => SetObjectListElement(objectId, BcdElements.InheritedObjects, objectIds);

    /// <summary>Gets inherited object references. <para>获取继承对象引用。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The inherited identifiers, or an empty list. <para>继承的标识符，或空列表。</para></returns>
    public IReadOnlyList<Guid> GetInheritedObjects(Guid objectId) => GetObjectListElement(objectId, BcdElements.InheritedObjects);

    /// <summary>Sets or clears the recovery sequence object list. <para>设置或清除恢复序列对象列表。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="objectIds">The recovery identifiers, or <see langword="null"/> to clear. <para>恢复标识符；为 <see langword="null"/> 时清除。</para></param>
    public void SetRecoverySequence(Guid objectId, IReadOnlyList<Guid>? objectIds) => SetObjectListElement(objectId, BcdElements.RecoverySequence, objectIds);

    /// <summary>Gets the recovery sequence object list. <para>获取恢复序列对象列表。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The recovery identifiers, or an empty list. <para>恢复标识符，或空列表。</para></returns>
    public IReadOnlyList<Guid> GetRecoverySequence(Guid objectId) => GetObjectListElement(objectId, BcdElements.RecoverySequence);

    /// <summary>Sets or clears the associated resume object reference. <para>设置或清除关联恢复对象引用。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="resumeObjectId">The resume object identifier, or <see langword="null"/> to clear. <para>恢复对象标识符；为 <see langword="null"/> 时清除。</para></param>
    public void SetAssociatedResumeObject(Guid objectId, Guid? resumeObjectId)
    {
        ValidateObjectId(objectId);
        if (resumeObjectId == Guid.Empty)
        {
            throw new ArgumentException("A BCD object identifier cannot be empty.", nameof(resumeObjectId));
        }

        var path = ElementsPath(FormatObjectId(objectId), BcdElements.AssociatedResumeObject);
        Mutate(hive => WriteBinaryOrDelete(hive, path, resumeObjectId is { } value ? BcdObjectReferenceCodec.Encode(value) : null));
    }

    /// <summary>Gets the associated resume object reference. <para>获取关联恢复对象引用。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The resume object identifier, or <see langword="null"/>. <para>恢复对象标识符，或 <see langword="null"/>。</para></returns>
    public Guid? GetAssociatedResumeObject(Guid objectId) => GetObjectReferenceElement(objectId, BcdElements.AssociatedResumeObject);

    /// <summary>Sets or clears the boot debugger boolean element. <para>设置或清除启动调试器布尔元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="enabled">The value, or <see langword="null"/> to clear. <para>值；为 <see langword="null"/> 时清除。</para></param>
    public void SetBootDebug(Guid objectId, bool? enabled) => SetBooleanElement(objectId, BcdElements.BootDebugEnabled, enabled);

    /// <summary>Gets the boot debugger boolean element. <para>获取启动调试器布尔元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The value, or <see langword="null"/>. <para>值，或 <see langword="null"/>。</para></returns>
    public bool? GetBootDebug(Guid objectId) => GetBooleanElement(objectId, BcdElements.BootDebugEnabled);

    /// <summary>Sets or clears the EMS boolean element. <para>设置或清除 EMS 布尔元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="enabled">The value, or <see langword="null"/> to clear. <para>值；为 <see langword="null"/> 时清除。</para></param>
    public void SetEmsEnabled(Guid objectId, bool? enabled) => SetBooleanElement(objectId, BcdElements.EmsEnabled, enabled);

    /// <summary>Gets the EMS boolean element. <para>获取 EMS 布尔元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The value, or <see langword="null"/>. <para>值，或 <see langword="null"/>。</para></returns>
    public bool? GetEmsEnabled(Guid objectId) => GetBooleanElement(objectId, BcdElements.EmsEnabled);

    /// <summary>Sets or clears the debugger type integer element. <para>设置或清除调试器类型整数元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <param name="value">The debugger type, or <see langword="null"/> to clear. <para>调试器类型；为 <see langword="null"/> 时清除。</para></param>
    public void SetDebuggerType(Guid objectId, int? value) => SetIntegerElement(objectId, BcdElements.DebuggerType, value);

    /// <summary>Gets the debugger type integer element. <para>获取调试器类型整数元素。</para></summary>
    /// <param name="objectId">The object identifier. <para>对象标识符。</para></param>
    /// <returns>The debugger type, or <see langword="null"/>. <para>调试器类型，或 <see langword="null"/>。</para></returns>
    public int? GetDebuggerType(Guid objectId) => GetIntegerElement(objectId, BcdElements.DebuggerType);

    /// <summary>Lists the BCD object identifiers present in the hive. <para>列出 hive 中存在的 BCD 对象标识符。</para></summary>
    /// <returns>The object identifiers. <para>对象标识符列表。</para></returns>
    public IReadOnlyList<Guid> ListObjects() =>
        Read(hive =>
        {
            using var objectsKey = hive.Root.OpenSubKey("Objects");
            if (objectsKey is null)
            {
                return Array.Empty<Guid>();
            }

            var result = new List<Guid>();
            foreach (var name in objectsKey.SubKeyNames)
            {
                if (Guid.TryParse(name, out var identifier))
                {
                    result.Add(identifier);
                }
            }

            return (IReadOnlyList<Guid>)result;
        }) ?? [];

    /// <summary>Lists BCD objects with their recognized well-known kinds. <para>列出 BCD 对象及其识别出的已知类型。</para></summary>
    /// <returns>The object descriptions. <para>对象描述列表。</para></returns>
    public IReadOnlyList<BcdObjectInfo> ListObjectInfo() =>
        ListObjects().Select(identifier => new BcdObjectInfo(identifier, BcdElements.GetObjectKind(identifier))).ToArray();

    private void SetStringElement(Guid objectId, string elementId, string? value)
    {
        ValidateObjectId(objectId);
        if (value is not null && (value.Length is < 1 or > MaximumStringBytes || string.IsNullOrWhiteSpace(value)))
        {
            throw new ArgumentException("A BCD string element is invalid.", nameof(value));
        }

        var path = ElementsPath(FormatObjectId(objectId), elementId);
        Mutate(hive => WriteStringOrDelete(hive, path, value));
    }

    private string? GetStringElement(Guid objectId, string elementId)
    {
        ValidateObjectId(objectId);
        return Read(hive => ReadString(hive, ElementsPath(FormatObjectId(objectId), elementId)));
    }

    private void SetDescriptorElement(Guid objectId, string elementId, byte[]? descriptor)
    {
        ValidateObjectId(objectId);
        ValidateDescriptor(descriptor);
        var path = ElementsPath(FormatObjectId(objectId), elementId);
        Mutate(hive => WriteBinaryOrDelete(hive, path, descriptor));
    }

    private byte[]? GetBinaryElement(Guid objectId, string elementId)
    {
        ValidateObjectId(objectId);
        return Read(hive => ReadBinary(hive, ElementsPath(FormatObjectId(objectId), elementId)));
    }

    private void SetObjectListElement(Guid objectId, string elementId, IReadOnlyList<Guid>? objectIds)
    {
        ValidateObjectId(objectId);
        if (objectIds is not null)
        {
            ValidateObjectIds(objectIds);
        }

        var path = ElementsPath(FormatObjectId(objectId), elementId);
        Mutate(hive => WriteBinaryOrDelete(hive, path, objectIds is null ? null : BcdObjectListCodec.Encode(objectIds)));
    }

    private IReadOnlyList<Guid> GetObjectListElement(Guid objectId, string elementId)
    {
        ValidateObjectId(objectId);
        return Read(hive => ReadBinary(hive, ElementsPath(FormatObjectId(objectId), elementId))) is { } data
            ? BcdObjectListCodec.Decode(data)
            : [];
    }

    private Guid? GetObjectReferenceElement(Guid objectId, string elementId)
    {
        ValidateObjectId(objectId);
        return Read(hive => ReadBinary(hive, ElementsPath(FormatObjectId(objectId), elementId))) is { } data
            ? BcdObjectReferenceCodec.Decode(data)
            : null;
    }

    private void SetBooleanElement(Guid objectId, string elementId, bool? value)
    {
        ValidateObjectId(objectId);
        var path = ElementsPath(FormatObjectId(objectId), elementId);
        Mutate(hive => WriteDwordOrDelete(hive, path, value.HasValue ? (value.Value ? 1 : 0) : (int?)null));
    }

    private bool? GetBooleanElement(Guid objectId, string elementId)
    {
        ValidateObjectId(objectId);
        return GetIntegerElement(objectId, elementId) is { } value ? value != 0 : null;
    }

    private void SetIntegerElement(Guid objectId, string elementId, int? value)
    {
        ValidateObjectId(objectId);
        var path = ElementsPath(FormatObjectId(objectId), elementId);
        Mutate(hive => WriteDwordOrDelete(hive, path, value));
    }

    private int? GetIntegerElement(Guid objectId, string elementId)
    {
        ValidateObjectId(objectId);
        return Read(hive => ReadDword(hive, ElementsPath(FormatObjectId(objectId), elementId)));
    }

    private void Mutate(Action<OfflineRegistryHive> action)
    {
        if (_sessionHive is not null)
        {
            action(_sessionHive);
            return;
        }

        using var session = BcdEditSession.Begin(_bcdPath);
        session.Apply(action);
        session.Commit();
    }

    private T Read<T>(Func<OfflineRegistryHive, T> reader)
    {
        if (_sessionHive is not null)
        {
            return reader(_sessionHive);
        }

        if (!File.Exists(_bcdPath))
        {
            return default!;
        }

        using var hive = OfflineRegistryHive.Open(_bcdPath);
        return reader(hive);
    }

    private static string ElementsPath(string objectGuid, string elementId) => string.Join('\\', "Objects", objectGuid, "Elements", elementId);

    private static string FormatObjectId(Guid objectId) => objectId.ToString("B").ToUpperInvariant();

    private static void ValidateObjectId(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            throw new ArgumentException("A BCD object identifier cannot be empty.", nameof(objectId));
        }
    }

    private static void ValidateObjectIds(IReadOnlyList<Guid> objectIds)
    {
        foreach (var identifier in objectIds)
        {
            if (identifier == Guid.Empty)
            {
                throw new ArgumentException("A BCD object identifier cannot be empty.", nameof(objectIds));
            }
        }
    }

    private static void ValidateDescriptor(byte[]? descriptor)
    {
        if (descriptor is { Length: < 1 or > MaximumDescriptorBytes })
        {
            throw new ArgumentException("A BCD device descriptor must be between 1 and 4096 bytes.", nameof(descriptor));
        }
    }

    private static void WriteDword(OfflineRegistryHive hive, string path, int value)
    {
        using var key = hive.Root.CreateSubKey(path);
        key.SetValue("Element", value, RegistryValueType.Dword);
    }

    private static void WriteDwordOrDelete(OfflineRegistryHive hive, string path, int? value)
    {
        if (value is null)
        {
            DeleteElement(hive, path);
            return;
        }

        WriteDword(hive, path, value.Value);
    }

    private static void WriteString(OfflineRegistryHive hive, string path, string value)
    {
        using var key = hive.Root.CreateSubKey(path);
        key.SetValue("Element", value, RegistryValueType.String);
    }

    private static void WriteStringOrDelete(OfflineRegistryHive hive, string path, string? value)
    {
        if (value is null)
        {
            DeleteElement(hive, path);
            return;
        }

        WriteString(hive, path, value);
    }

    private static void WriteBinary(OfflineRegistryHive hive, string path, byte[] value)
    {
        using var key = hive.Root.CreateSubKey(path);
        key.SetValue("Element", value, RegistryValueType.Binary);
    }

    private static void WriteBinaryOrDelete(OfflineRegistryHive hive, string path, byte[]? value)
    {
        if (value is null)
        {
            DeleteElement(hive, path);
            return;
        }

        WriteBinary(hive, path, value);
    }

    private static void DeleteElement(OfflineRegistryHive hive, string path)
    {
        using var key = hive.Root.OpenSubKey(path);
        key?.DeleteValue("Element");
    }

    private static int? ReadDword(OfflineRegistryHive hive, string path)
    {
        using var key = hive.Root.OpenSubKey(path);
        return key?.GetValue("Element") is int value ? value : null;
    }

    private static string? ReadString(OfflineRegistryHive hive, string path)
    {
        using var key = hive.Root.OpenSubKey(path);
        return key?.GetValue("Element") as string;
    }

    private static byte[]? ReadBinary(OfflineRegistryHive hive, string path)
    {
        using var key = hive.Root.OpenSubKey(path);
        return key?.GetValue("Element") as byte[];
    }

    private static Guid? ReadObjectReference(OfflineRegistryHive hive, string path)
        => ReadBinary(hive, path) is { } data ? BcdObjectReferenceCodec.Decode(data) : null;
}