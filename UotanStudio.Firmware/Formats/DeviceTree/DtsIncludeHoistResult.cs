namespace UotanStudio.Firmware.Formats.DeviceTree;

/// <summary>
/// Controls how <see cref="DtsIncludeHoister"/> turns inlined DTS content back into an <c>#include</c> directive.
/// <para>控制 <see cref="DtsIncludeHoister"/> 如何把已内联的 DTS 内容还原为 <c>#include</c> 指令。</para>
/// </summary>
public sealed class DtsIncludeHoistOptions
{
    /// <summary>Required path of the existing DTSI file that is the source of truth.
    /// <para>必填的既存 DTSI 文件路径，作为事实来源。</para></summary>
    /// <value>Absolute or relative path resolvable from the working directory; the file must exist and be readable.
    /// <para>可相对工作目录解析的绝对或相对路径；文件必须存在且可读。</para></value>
    public string DtsiPath { get; set; } = string.Empty;

    /// <summary>Operand written inside the emitted include directive.
    /// <para>写入所生成 include 指令的操作数。</para></summary>
    /// <value>Defaults to <see langword="null"/>, meaning the file name of <see cref="DtsiPath"/>.
    /// <para>默认 <see langword="null"/>，表示取 <see cref="DtsiPath"/> 的文件名。</para></value>
    public string? IncludeOperand { get; set; }

    /// <summary>Whether the operand uses angle brackets instead of quotation marks.
    /// <para>操作数是否使用尖括号而非引号。</para></summary>
    /// <value><see langword="false"/> emits <c>#include "name"</c>; <see langword="true"/> emits <c>#include &lt;name&gt;</c>.
    /// <para><see langword="false"/> 输出 <c>#include "name"</c>；<see langword="true"/> 输出 <c>#include &lt;name&gt;</c>。</para></value>
    public bool UseAngleBrackets { get; set; }

    /// <summary>Directories used when preprocessing the target DTS and the DTSI.
    /// <para>预处理目标 DTS 与 DTSI 时使用的搜索目录。</para></summary>
    /// <value>Mutable list; empty by default. The DTSI directory is always searched first.
    /// <para>可变列表，默认为空；DTSI 所在目录总会优先搜索。</para></value>
    public List<string> IncludePaths { get; } = [];

    /// <summary>Macros defined while preprocessing the target DTS and the DTSI.
    /// <para>预处理目标 DTS 与 DTSI 时定义的宏。</para></summary>
    /// <value>Mutable dictionary compared case-sensitively; empty by default. The merged document must be compiled with the same defines.
    /// <para>可变字典，键区分大小写，默认为空；合并后的文档必须使用相同的宏定义编译。</para></value>
    public Dictionary<string, string> Defines { get; } = new(StringComparer.Ordinal);

    /// <summary>Base directory for relative includes of the target DTS.
    /// <para>目标 DTS 相对包含的基准目录。</para></summary>
    /// <value><see langword="null"/> falls back to the DTSI directory; <see cref="DtsIncludeHoister.HoistFile"/> defaults to the DTS file's directory.
    /// <para><see langword="null"/> 时回退到 DTSI 目录；<see cref="DtsIncludeHoister.HoistFile"/> 默认取 DTS 文件所在目录。</para></value>
    public string? BaseDirectory { get; set; }

    /// <summary>Whether root-level properties covered by the DTSI are also hoisted.
    /// <para>DTSI 已覆盖的根属性是否同样被外提。</para></summary>
    /// <value><see langword="true"/> by default; <see langword="false"/> keeps every root property in the DTS.
    /// <para>默认 <see langword="true"/>；为 <see langword="false"/> 时所有根属性都保留在 DTS 中。</para></value>
    public bool HoistRootProperties { get; set; } = true;

    /// <summary>Whether the result must be re-preprocessed and compared with the original tree.
    /// <para>结果是否必须重新预处理并与原始树比较。</para></summary>
    /// <value><see langword="true"/> by default; a failed verification still returns the best-effort text but sets <see cref="DtsIncludeHoistResult.IsVerified"/> to <see langword="false"/>.
    /// <para>默认 <see langword="true"/>；验证失败时仍返回尽力而为的文本，但 <see cref="DtsIncludeHoistResult.IsVerified"/> 为 <see langword="false"/>。</para></value>
    public bool VerifyRoundTrip { get; set; } = true;

    /// <summary>Formatting options used when writing the residual DTS.
    /// <para>写出残余 DTS 时使用的格式选项。</para></summary>
    /// <value>A fresh default instance; callers may set <see cref="DtsWriteOptions.IndentSize"/> and related switches.
    /// <para>新的默认实例；调用方可设置 <see cref="DtsWriteOptions.IndentSize"/> 等开关。</para></value>
    public DtsWriteOptions WriteOptions { get; set; } = new();
}

/// <summary>
/// Outcome of one reverse-preprocessing run: the rewritten DTS, the unchanged DTSI, and the verification state.
/// <para>一次反向预处理的结果：重写后的 DTS、未改动的 DTSI 与验证状态。</para>
/// </summary>
public sealed class DtsIncludeHoistResult
{
    /// <summary>The rewritten DTS text, starting with the include directive when anything was hoisted.
    /// <para>重写后的 DTS 文本；存在外提内容时以 include 指令开头。</para></summary>
    /// <value>Canonical DTS text produced by <see cref="DtsWriter"/>; never <see langword="null"/>.
    /// <para>由 <see cref="DtsWriter"/> 生成的规范 DTS 文本，永不为 <see langword="null"/>。</para></value>
    public string DtsText { get; }

    /// <summary>The DTSI path that was used as the source of truth.
    /// <para>作为事实来源使用的 DTSI 路径。</para></summary>
    /// <value>Full path of the input DTSI; echoed unchanged in the result.
    /// <para>输入 DTSI 的完整路径；结果中原样回显。</para></value>
    public string DtsiPath { get; }

    /// <summary>Paths of child nodes fully covered by the DTSI and therefore removed from the DTS.
    /// <para>被 DTSI 完整覆盖、已从 DTS 中移除的子节点路径。</para></summary>
    /// <value>Absolute node paths in input order; empty when nothing was hoisted.
    /// <para>按输入顺序的绝对节点路径；未外提任何内容时为空。</para></value>
    public IReadOnlyList<string> HoistedNodePaths { get; }

    /// <summary>Root property names covered by the DTSI and therefore removed from the DTS.
    /// <para>被 DTSI 覆盖、已从 DTS 中移除的根属性名。</para></summary>
    /// <value>Property names in input order; empty when root properties were kept.
    /// <para>按输入顺序的属性名；根属性被保留时为空。</para></value>
    public IReadOnlyList<string> HoistedRootProperties { get; }

    /// <summary>Diagnostics from preprocessing and from the verification step.
    /// <para>预处理与验证步骤产生的诊断信息。</para></summary>
    /// <value>Ordered list; an empty list means no problem was detected. Never <see langword="null"/>.
    /// <para>有序列表；为空表示未发现问题，永不为 <see langword="null"/>。</para></value>
    public IReadOnlyList<DtsPreprocessDiagnostic> Diagnostics { get; }

    /// <summary>Whether re-preprocessing <see cref="DtsText"/> reproduced the original tree exactly.
    /// <para>重新预处理 <see cref="DtsText"/> 是否精确还原了原始树。</para></summary>
    /// <value><see langword="true"/> when node, property, value and order all match; <see langword="false"/> when verification was disabled or failed.
    /// <para>节点、属性、值与顺序全部一致时为 <see langword="true"/>；验证被禁用或失败时为 <see langword="false"/>。</para></value>
    public bool IsVerified { get; }

    /// <summary>Whether the verified tree is also byte-identical, including phandle numbering.
    /// <para>已验证的树是否同时逐字节相同（含 phandle 编号）。</para></summary>
    /// <value><see langword="true"/> when every property value matches raw bytes; <see langword="false"/> when references were renumbered or verification failed.
    /// <para>所有属性值逐字节一致时为 <see langword="true"/>；引用被重新编号或验证失败时为 <see langword="false"/>。</para></value>
    public bool IsExact { get; }

    /// <summary>Human-readable reason of the last verification failure.
    /// <para>最后一次验证失败的人类可读原因。</para></summary>
    /// <value><see langword="null"/> when verified or verification was disabled; otherwise the first structural difference.
    /// <para>已验证或禁用验证时为 <see langword="null"/>；否则为首个结构差异描述。</para></value>
    public string? VerificationFailure { get; }

    internal DtsIncludeHoistResult(
        string dtsText,
        string dtsiPath,
        IReadOnlyList<string> hoistedNodePaths,
        IReadOnlyList<string> hoistedRootProperties,
        IReadOnlyList<DtsPreprocessDiagnostic> diagnostics,
        bool isVerified,
        bool isExact,
        string? verificationFailure)
    {
        DtsText = dtsText;
        DtsiPath = dtsiPath;
        HoistedNodePaths = hoistedNodePaths;
        HoistedRootProperties = hoistedRootProperties;
        Diagnostics = diagnostics;
        IsVerified = isVerified;
        IsExact = isExact;
        VerificationFailure = verificationFailure;
    }
}