using UotanStudio.Diagnostics;

namespace UotanStudio.Firmware.Diagnostics;

/// <summary>
/// The failure codes the firmware library raises for the embedded APK and HAP signature paths. Each code is
/// <c>fw.&lt;format&gt;.&lt;reason&gt;</c>, so the host can localize the dialog while the English diagnostic text keeps
/// going to the log.
/// <para>固件库为内嵌 APK 与 HAP 签名路径抛出的失败码。每个码为 <c>fw.&lt;format&gt;.&lt;reason&gt;</c>，使宿主可以
/// 本地化弹窗，同时英文诊断文本继续写入日志。</para>
/// </summary>
public static class FirmwareErrorCodes
{
    /// <summary>The input file or entry does not exist. <para>输入文件或条目不存在。</para></summary>
    public static readonly ErrorCode NotFound = ErrorCode.Create("fw", "apk", "not_found");

    /// <summary>A required argument is missing or inconsistent. <para>必需参数缺失或互相矛盾。</para></summary>
    public static readonly ErrorCode InvalidArgument = ErrorCode.Create("fw", "apk", "invalid_argument");

    /// <summary>The signature options describe an impossible scheme set. <para>签名选项描述了不可行的方案组合。</para></summary>
    public static readonly ErrorCode InvalidOptions = ErrorCode.Create("fw", "apk", "invalid_options");

    /// <summary>A ZIP or signing block entry name is unsafe or malformed. <para>ZIP 或签名块条目名不安全或格式错误。</para></summary>
    public static readonly ErrorCode EntryInvalid = ErrorCode.Create("fw", "apk", "entry_invalid");

    /// <summary>The input exceeds a declared decompression or manifest budget. <para>输入超过声明的解压或清单预算。</para></summary>
    public static readonly ErrorCode LimitExceeded = ErrorCode.Create("fw", "apk", "limit_exceeded");

    /// <summary>The archive changed while it was being signed. <para>归档在签名过程中发生变化。</para></summary>
    public static readonly ErrorCode ArchiveChanged = ErrorCode.Create("fw", "apk", "archive_changed");

    /// <summary>The stream ended before a required structure was complete. <para>流在必需结构完成前结束。</para></summary>
    public static readonly ErrorCode Truncated = ErrorCode.Create("fw", "apk", "truncated");

    /// <summary>A declared length does not match the bytes actually present. <para>声明长度与实际字节不一致。</para></summary>
    public static readonly ErrorCode SizeMismatch = ErrorCode.Create("fw", "apk", "size_mismatch");

    /// <summary>A digest or signature does not verify. <para>摘要或签名校验失败。</para></summary>
    public static readonly ErrorCode SignatureInvalid = ErrorCode.Create("fw", "apk", "signature_invalid");

    /// <summary>The key material cannot serve the requested purpose. <para>密钥材料无法用于请求的用途。</para></summary>
    public static readonly ErrorCode KeyInvalid = ErrorCode.Create("fw", "apk", "key_invalid");

    /// <summary>The container uses a format this build does not implement. <para>容器使用了本次构建未实现的格式。</para></summary>
    public static readonly ErrorCode UnsupportedFormat = ErrorCode.Create("fw", "apk", "unsupported_format");

    /// <summary>A source image or filesystem structure is truncated, malformed or inconsistent.
    /// <para>源镜像或文件系统结构被截断、畸形或不一致。</para></summary>
    public static readonly ErrorCode FileSystemCorrupted = ErrorCode.Create("fw", "filesystem", "corrupted");

    /// <summary>The source image uses a filesystem feature this build does not support.
    /// <para>源镜像使用了本次构建不支持的文件系统特性。</para></summary>
    public static readonly ErrorCode FileSystemUnsupported = ErrorCode.Create("fw", "filesystem", "unsupported_feature");

    /// <summary>An archive container or its metadata is corrupt.
    /// <para>归档容器或其元数据损坏。</para></summary>
    public static readonly ErrorCode ArchiveCorrupted = ErrorCode.Create("fw", "archive", "corrupted");

    /// <summary>The archive uses a container or compression feature this build does not support.
    /// <para>归档使用了本次构建不支持的容器或压缩特性。</para></summary>
    public static readonly ErrorCode ArchiveUnsupported = ErrorCode.Create("fw", "archive", "unsupported_feature");

    /// <summary>An executable image is corrupt. <para>可执行镜像损坏。</para></summary>
    public static readonly ErrorCode ExecutableCorrupted = ErrorCode.Create("fw", "executable", "corrupted");

    /// <summary>The executable uses an encoding this build does not support.
    /// <para>可执行文件使用了本次构建不支持的编码。</para></summary>
    public static readonly ErrorCode ExecutableUnsupported = ErrorCode.Create("fw", "executable", "unsupported_feature");

    /// <summary>A patch stream is corrupt. <para>补丁流损坏。</para></summary>
    public static readonly ErrorCode PatchingCorrupted = ErrorCode.Create("fw", "patching", "corrupted");

    /// <summary>The patch uses an operation this build does not support.
    /// <para>补丁使用了本次构建不支持的操作。</para></summary>
    public static readonly ErrorCode PatchingUnsupported = ErrorCode.Create("fw", "patching", "unsupported_feature");

    /// <summary>An OTA payload or its manifest is corrupt. <para>OTA 负载或其清单损坏。</para></summary>
    public static readonly ErrorCode PayloadCorrupted = ErrorCode.Create("fw", "payload", "corrupted");

    /// <summary>A compound document container is corrupt. <para>复合文档容器损坏。</para></summary>
    public static readonly ErrorCode CompoundFileCorrupted = ErrorCode.Create("fw", "compound", "corrupted");

    /// <summary>A Qualcomm QCN record is malformed or mismatched.
    /// <para>高通 QCN 记录格式错误或不匹配。</para></summary>
    public static readonly ErrorCode QcnInvalid = ErrorCode.Create("fw", "qcn", "invalid");
}