using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.Diag;

/// <summary>
/// Version information decoded from the DIAG version response (DIAG_VERNO_F): the modem compile and release
/// stamps, the version directory that names the chip platform, and the identity fields repeated by the first
/// numbered NV items.
/// <para>从 DIAG 版本应答（DIAG_VERNO_F）解码出的版本信息：调制解调器的编译与发布时间戳、命名芯片平台的
/// 版本目录，以及前几个编号 NV 条目所重复的身份字段。</para>
/// </summary>
/// <param name="CompileDate">Compile date field of the response, blank when the device left it empty.
/// <para>应答中的编译日期字段；设备留空时为空串。</para></param>
/// <param name="CompileTime">Compile time field of the response, blank when the device left it empty.
/// <para>应答中的编译时间字段；设备留空时为空串。</para></param>
/// <param name="ReleaseDate">Release date field of the response, blank when the device left it empty.
/// <para>应答中的发布日期字段；设备留空时为空串。</para></param>
/// <param name="ReleaseTime">Release time field of the response, blank when the device left it empty.
/// <para>应答中的发布时间字段；设备留空时为空串。</para></param>
/// <param name="VersionDirectory">Version directory field of the response, blank when the device left it empty.
/// <para>应答中的版本目录字段；设备留空时为空串。</para></param>
/// <param name="StationClassMark">Station class mark byte. <para>站点类别标记字节。</para></param>
/// <param name="MobileCaiRevision">Mobile CAI revision byte. <para>移动台 CAI 版本字节。</para></param>
/// <param name="MobileModel">Mobile model byte. <para>移动台型号字节。</para></param>
/// <param name="MobileFirmwareRevision">Mobile firmware revision, or <see langword="null"/> when the response ended
/// before the field. <para>移动台固件版本；应答在字段之前结束时为 <see langword="null"/>。</para></param>
public sealed record DiagVersionInfo(
    string CompileDate,
    string CompileTime,
    string ReleaseDate,
    string ReleaseTime,
    string VersionDirectory,
    byte StationClassMark,
    byte MobileCaiRevision,
    byte MobileModel,
    ushort? MobileFirmwareRevision)
{
    /// <summary>
    /// Modem build stamp as the device reports it, "<c>compile date compile time</c>"; blank when the compile date
    /// is blank.
    /// <para>设备上报的调制解调器构建时间戳，即“<c>编译日期 编译时间</c>”；编译日期为空时为空串。</para>
    /// </summary>
    public string CompiledAt => CompileDate.Length == 0 ? string.Empty : $"{CompileDate} {CompileTime}".TrimEnd();

    /// <summary>
    /// Chip platform named by the version directory: the text before the first dot, upper-cased, so
    /// <c>sm7150.g</c> reads <c>SM7150</c>; a directory without a dot is upper-cased whole. Blank when the
    /// directory is blank.
    /// <para>版本目录所命名的芯片平台：第一个点号之前的文本并转为大写，因此 <c>sm7150.g</c> 读作 <c>SM7150</c>；
    /// 不含点号的目录整体转为大写。目录为空时为空串。</para>
    /// </summary>
    public string ChipPlatform
    {
        get
        {
            var head = VersionDirectory;
            var dot = head.IndexOf('.');
            if (dot >= 0)
            {
                head = head[..dot];
            }

            return head.ToUpperInvariant();
        }
    }
}

/// <summary>
/// Extended build identity decoded from the DIAG extended build id response (DIAG_EXT_BUILD_ID_F).
/// <para>从 DIAG 扩展 Build ID 应答（DIAG_EXT_BUILD_ID_F）解码出的扩展构建身份。</para>
/// </summary>
/// <param name="MsmVersion">Raw MSM version word; the encoding is target-specific and is therefore passed through
/// undecoded. <para>原始 MSM 版本字；其编码随目标而异，因此原样透传而不解码。</para></param>
/// <param name="ModelNumber">Raw second identity word; its meaning is target-specific and it is passed through
/// undecoded. <para>原始第二个身份字；含义随目标而异，原样透传而不解码。</para></param>
/// <param name="BuildInfo">Null-terminated build string, the baseband version the device reports.
/// <para>以 NUL 结尾的构建字符串，即设备上报的基带版本。</para></param>
/// <param name="ModelString">Null-terminated model string that follows the build string; blank when the device
/// sends none. <para>构建字符串之后以 NUL 结尾的型号字符串；设备未发送时为空串。</para></param>
public sealed record DiagBuildIdentity(uint MsmVersion, uint ModelNumber, string BuildInfo, string ModelString);

/// <summary>
/// Decodes the read-only DIAG identity responses: the version response and the extended build id response.
/// <para>解码只读的 DIAG 身份应答：版本应答与扩展 Build ID 应答。</para>
/// </summary>
public static class DiagIdentityPacket
{
    private const int CompileDateOffset = 1;
    private const int CompileDateBytes = 11;
    private const int CompileTimeOffset = 12;
    private const int CompileTimeBytes = 8;
    private const int ReleaseDateOffset = 20;
    private const int ReleaseDateBytes = 11;
    private const int ReleaseTimeOffset = 31;
    private const int ReleaseTimeBytes = 8;
    private const int VersionDirectoryOffset = 39;
    private const int VersionDirectoryBytes = 8;
    private const int StationClassMarkOffset = 47;
    private const int FirmwareRevisionOffset = 50;
    private const int MaximumTextBytes = 256;

    /// <summary>
    /// Decodes a version response payload that starts at the command byte.
    /// <para>解码从命令字节开始的版本应答负载。</para>
    /// </summary>
    /// <param name="payload">The response starting at the <see cref="DiagConstants.VersionRequest"/> byte.
    /// <para>以 <see cref="DiagConstants.VersionRequest"/> 字节开始的应答。</para></param>
    /// <returns>The decoded version information. <para>解码出的版本信息。</para></returns>
    /// <exception cref="InvalidDataException">The payload carries a foreign command byte or ends before the
    /// version directory. <para>负载的命令字节不符，或在版本目录之前结束。</para></exception>
    public static DiagVersionInfo DecodeVersion(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < VersionDirectoryOffset + VersionDirectoryBytes ||
            payload[0] != DiagConstants.VersionRequest)
        {
            throw new InvalidDataException("The version response is truncated or carries a foreign command byte.");
        }

        return new DiagVersionInfo(
            DecodeField(payload.Slice(CompileDateOffset, CompileDateBytes)),
            DecodeField(payload.Slice(CompileTimeOffset, CompileTimeBytes)),
            DecodeField(payload.Slice(ReleaseDateOffset, ReleaseDateBytes)),
            DecodeField(payload.Slice(ReleaseTimeOffset, ReleaseTimeBytes)),
            DecodeField(payload.Slice(VersionDirectoryOffset, VersionDirectoryBytes)),
            payload[StationClassMarkOffset],
            payload[StationClassMarkOffset + 1],
            payload[StationClassMarkOffset + 2],
            payload.Length >= FirmwareRevisionOffset + sizeof(ushort)
                ? BinaryPrimitives.ReadUInt16LittleEndian(payload[FirmwareRevisionOffset..])
                : null);
    }

    /// <summary>
    /// Decodes an extended build id response payload that starts at the command byte. The two identity words follow
    /// the command byte; the build string is the first NUL-terminated printable run after them, and any non-printable
    /// bytes a target inserts between the words and that string are skipped rather than interpreted.
    /// <para>解码从命令字节开始的扩展 Build ID 应答负载。命令字节之后是两个身份字；构建字符串是其后第一段以 NUL
    /// 结尾的可打印文本，目标在身份字与该字符串之间插入的非打印字节被跳过而不作解释。</para>
    /// </summary>
    /// <param name="payload">The response starting at the <see cref="DiagConstants.ExtBuildIdRequest"/> byte.
    /// <para>以 <see cref="DiagConstants.ExtBuildIdRequest"/> 字节开始的应答。</para></param>
    /// <returns>The decoded build identity. <para>解码出的构建身份。</para></returns>
    /// <exception cref="InvalidDataException">The payload carries a foreign command byte or ends before the two
    /// identity words. <para>负载的命令字节不符，或在两个身份字之前结束。</para></exception>
    public static DiagBuildIdentity DecodeBuildId(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < DiagConstants.BuildIdPrefixBytes || payload[0] != DiagConstants.ExtBuildIdRequest)
        {
            throw new InvalidDataException("The build id response is truncated or carries a foreign command byte.");
        }

        var msmVersion = BinaryPrimitives.ReadUInt32LittleEndian(payload[1..]);
        var modelNumber = BinaryPrimitives.ReadUInt32LittleEndian(payload[5..]);
        var text = payload[DiagConstants.BuildIdPrefixBytes..];
        var start = 0;
        while (start < text.Length && !IsPrintable(text[start]))
        {
            start++;
        }

        text = text[start..];
        var terminator = text.IndexOf((byte)0);
        var buildInfo = DecodeText(terminator >= 0 ? text[..terminator] : text);
        string model = string.Empty;
        if (terminator >= 0)
        {
            text = text[(terminator + 1)..];
            terminator = text.IndexOf((byte)0);
            model = DecodeText(terminator >= 0 ? text[..terminator] : text);
        }

        return new DiagBuildIdentity(msmVersion, modelNumber, buildInfo, model);
    }

    private static bool IsPrintable(byte value) => value is >= 0x20 and < 0x7F;

    private static string DecodeField(ReadOnlySpan<byte> field)
    {
        var terminator = field.IndexOf((byte)0);
        return DecodeText(terminator >= 0 ? field[..terminator] : field);
    }

    private static string DecodeText(ReadOnlySpan<byte> text)
    {
        if (text.Length > MaximumTextBytes)
        {
            text = text[..MaximumTextBytes];
        }

        Span<char> characters = stackalloc char[MaximumTextBytes];
        for (var index = 0; index < text.Length; index++)
        {
            characters[index] = IsPrintable(text[index]) ? (char)text[index] : ' ';
        }

        return new string(characters[..text.Length]).Trim();
    }
}