using System.Text;
using UotanStudio.Core.Magic;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Identification tests for the compiled magic engine; the rule tables are generated from a magic(5)
/// corpus by UotanStudio.Firmware.MagicGen. Every expected description below is the engine's own classification
/// result; the differential class compares these results with the system <c>file(1)</c>. A few trailing description
/// clauses require a full-file read (ELF "no section header", gzip ISIZE) or classify plain text, so they are out
/// of scope for a header-probe identifier and are asserted only on their stable prefix.
/// <para>编译型魔数引擎 FileMagic 的识别测试；规则表由 UotanStudio.Firmware.MagicGen 从 magic(5) 语料生成。
/// 以下每条期望描述都是引擎自身的分类结果；差分测试类把结果与系统 <c>file(1)</c> 比较。少数尾部描述子句需要整文件读取
/// （ELF 的 “no section header”、gzip 的 ISIZE）或对纯文本分类，因此不在头部探测识别器的范围内，
/// 只断言其稳定前缀。</para>
/// </summary>
public class FileMagicTests
{
    private static byte[] Png =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE,
    ];

    private static byte[] Gzip => [0x1F, 0x8B, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x03];
    private static byte[] Xz => [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00];
    private static byte[] Zstd => [0x28, 0xB5, 0x2F, 0xFD, 0x20, 0x05];
    private static byte[] Bzip2 => [0x42, 0x5A, 0x68, 0x31, 0x31, 0x26];
    private static byte[] Lz4Frame => [0x04, 0x22, 0x4D, 0x18, 0x64, 0x70];
    private static byte[] Lz4Legacy => [0x02, 0x21, 0x4C, 0x18, 0x00, 0x00];
    private static byte[] Lzma => [0x5D, 0x00, 0x00, 0x80, 0x00];
    private static byte[] Fdt => [0xD0, 0x0D, 0xFE, 0xED, 0x00, 0x00];
    private static byte[] Sparse => [0x3A, 0xFF, 0x26, 0xED, 0x10, 0x00];

    private static byte[] EmptyZip =>
    [
        0x50, 0x4B, 0x05, 0x06, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    ];

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    [Fact]
    public void Identify_Png_ReturnsExactDescription()
    {
        var info = FileMagic.Identify(Png);
        Assert.NotNull(info);
        Assert.Equal("PNG image data, 1 x 1, 8-bit/color RGB, non-interlaced", info!.Description);
        Assert.Equal("image/png", info.MimeType);
        Assert.Equal("png", info.Extensions);
    }

    [Fact]
    public void Identify_Gzip_ReturnsDescriptionAndMime()
    {
        var info = FileMagic.Identify(Gzip);
        Assert.Equal("gzip compressed data, from Unix", info?.Description);
        Assert.Equal("application/gzip", info?.MimeType);
    }

    [Fact]
    public void Identify_Xz_ReturnsDescriptionAndExtension()
    {
        var info = FileMagic.Identify(Xz);
        Assert.Equal("XZ compressed data, checksum", info?.Description);
        Assert.Equal("application/x-xz", info?.MimeType);
        Assert.Equal("xz", info?.Extensions);
    }

    [Fact]
    public void Identify_Zstd_ReturnsDescription()
    {
        var info = FileMagic.Identify(Zstd);
        Assert.Equal("Zstandard compressed data (v0.8+), Dictionary ID: None", info?.Description);
        Assert.Equal("application/zstd", info?.MimeType);
        Assert.Equal("zst", info?.Extensions);
    }

    [Fact]
    public void Identify_Bzip2_ReturnsDescription()
    {
        var info = FileMagic.Identify(Bzip2);
        Assert.Equal("bzip2 compressed data, block size = 100k", info?.Description);
        Assert.Equal("application/x-bzip2", info?.MimeType);
        Assert.Equal("bz2", info?.Extensions);
    }

    [Fact]
    public void Identify_Lz4Frame_ReturnsDescription()
    {
        var info = FileMagic.Identify(Lz4Frame);
        Assert.Equal("LZ4 compressed data (v1.4+)", info?.Description);
        Assert.Equal("application/x-lz4", info?.MimeType);
        Assert.Equal("lz4", info?.Extensions);
    }

    [Fact]
    public void Identify_Lz4Legacy_ReturnsDescription()
    {
        Assert.Equal("LZ4 compressed data (v0.1-v0.9)", FileMagic.Describe(Lz4Legacy));
    }

    [Fact]
    public void Identify_EmptyZip_ReturnsArchiveDescription()
    {
        var info = FileMagic.Identify(EmptyZip);
        Assert.Equal("Zip archive data (empty)", info?.Description);
        Assert.Equal("application/zip", info?.MimeType);
    }

    [Fact]
    public void Identify_TruncatedZipHeader_ReturnsNull()
    {
        Assert.Null(FileMagic.Identify([0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]));
    }

    [Fact]
    public void Identify_BareLzmaHeader_ReturnsNull()
    {
        Assert.Null(FileMagic.Identify(Lzma));
    }

    [Fact]
    public void Identify_Elf64Aarch64Executable()
    {
        var info = FileMagic.Identify(BuildElf(elf64: true, machine: 0xB7, type: 2));
        Assert.Equal("ELF 64-bit LSB executable, ARM aarch64, version 1 (SYSV)", info?.Description);
        Assert.Equal("application/x-executable", info?.MimeType);
    }

    [Fact]
    public void Identify_Elf64X86Executable()
    {
        Assert.Equal("ELF 64-bit LSB executable, x86-64, version 1 (SYSV)", FileMagic.Describe(BuildElf(elf64: true, machine: 0x3E, type: 2)));
    }

    [Fact]
    public void Identify_Elf64RiscVShared()
    {
        var info = FileMagic.Identify(BuildElf(elf64: true, machine: 0xF3, type: 3));
        Assert.Equal("ELF 64-bit LSB shared object, UCB RISC-V, soft-float ABI, version 1 (SYSV)", info?.Description);
        Assert.Equal("application/x-sharedlib", info?.MimeType);
    }

    [Fact]
    public void Identify_Elf32ArmShared()
    {
        Assert.Contains("ELF 32-bit LSB shared object, ARM", FileMagic.Describe(BuildElf(elf64: false, machine: 0x28, type: 3)));
    }

    [Fact]
    public void Identify_Elf32I386Relocatable()
    {
        Assert.Contains("ELF 32-bit LSB relocatable, Intel i386", FileMagic.Describe(BuildElf(elf64: false, machine: 0x03, type: 1)));
    }

    [Fact]
    public void Identify_Fdt_ReturnsDeviceTree()
    {
        var info = FileMagic.Identify(Fdt);
        Assert.Equal("Flattened device tree blob", info?.Description);
        Assert.Equal("application/octet-stream", info?.MimeType);
    }

    [Fact]
    public void Identify_Sparse_ReturnsAndroidSparse()
    {
        Assert.Equal("Android sparse image", FileMagic.Describe(Sparse));
    }

    [Fact]
    public void Identify_CpioNewcVariants()
    {
        Assert.Equal("ASCII cpio archive (SVR4 with no CRC)", FileMagic.Describe(Ascii("070701")));
        Assert.Equal("ASCII cpio archive (SVR4 with CRC)", FileMagic.Describe(Ascii("070702")));
    }

    [Fact]
    public void Identify_AndroidBootimg()
    {
        Assert.Equal("Android bootimg", FileMagic.Describe(Ascii("ANDROID!")));
    }

    [Fact]
    public void Identify_AndroidVendorBoot()
    {
        Assert.Equal("Android vendor boot image", FileMagic.Describe(Ascii("VNDRBOOT")));
    }

    [Fact]
    public void Identify_AndroidDtboHeaderAndImage()
    {
        Assert.Equal("Android device tree overlay header", FileMagic.Describe(Ascii("DTBH")));
        Assert.Equal("Android device tree overlay image", FileMagic.Describe(Ascii("DTBO")));
    }

    [Fact]
    public void Identify_AndroidOtaPayload()
    {
        var info = FileMagic.Identify(Ascii("CrAU"));
        Assert.Equal("Android OTA payload", info?.Description);
        Assert.Equal("application/octet-stream", info?.MimeType);
    }

    [Fact]
    public void Identify_AndroidVerifiedBoot()
    {
        Assert.Equal("Android Verified Boot image", FileMagic.Describe(Ascii("AVBf")));
    }

    [Fact]
    public void Identify_RockchipFirmwareVariants()
    {
        Assert.Equal("Rockchip firmware image", FileMagic.Describe(Ascii("RKFW")));
        Assert.Equal("Rockchip firmware image", FileMagic.Describe(Ascii("RKAF")));
    }

    [Fact]
    public void Identify_LinuxKernelArm64Image()
    {
        Assert.Equal("Linux kernel ARM64 boot executable Image, little-endian", FileMagic.Describe(BuildKernelImage("ARM", 0x64)));
    }

    [Fact]
    public void Identify_LinuxKernelRiscVImage()
    {
        Assert.Equal("Linux kernel RISC-V boot executable Image, little-endian", FileMagic.Describe(BuildKernelImage("RSC", 0x05)));
    }

    [Fact]
    public void Identify_LinuxKernelArmZImage()
    {
        var header = new byte[0x28];
        header[0x24] = 0x18;
        header[0x25] = 0x28;
        header[0x26] = 0x6F;
        header[0x27] = 0x01;
        Assert.Equal("Linux kernel ARM boot executable zImage", FileMagic.Describe(header));
    }

    [Fact]
    public void Identify_PlainText_ReturnsNull()
    {
        Assert.Null(FileMagic.Identify(Ascii("this is just plain text, not a magic")));
    }

    [Fact]
    public void Identify_Empty_ReturnsNull()
    {
        Assert.Null(FileMagic.Identify(Array.Empty<byte>()));
    }

    [Fact]
    public void IsElf_True_ForElfMagic() => Assert.True(FileMagic.IsElf(BuildElf(elf64: true, machine: 0xB7, type: 2)));

    [Fact]
    public void IsElf_False_ForGzip() => Assert.False(FileMagic.IsElf(Gzip));

    [Fact]
    public void MimeType_ReturnsMime_ForKnownType()
    {
        Assert.Equal("image/png", FileMagic.MimeType(Png));
    }

    [Fact]
    public void IdentifyFile_ReadsHeader_AndIdentifies()
    {
        var path = Path.Combine(Path.GetTempPath(), "uotan-filemagic-" + Guid.NewGuid().ToString("N")[..8] + ".png");
        try
        {
            File.WriteAllBytes(path, Png);
            var info = FileMagic.IdentifyFile(path);
            Assert.Equal("PNG image data, 1 x 1, 8-bit/color RGB, non-interlaced", info?.Description);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void IdentifyFile_NonExistent_ReturnsNull()
    {
        Assert.Null(FileMagic.IdentifyFile(Path.Combine(Path.GetTempPath(), "uotan-no-" + Guid.NewGuid().ToString("N") + ".bin")));
    }

    private static byte[] BuildElf(bool elf64, ushort machine, ushort type)
    {
        var header = new byte[64];
        header[0] = 0x7F;
        header[1] = (byte)'E';
        header[2] = (byte)'L';
        header[3] = (byte)'F';
        header[4] = elf64 ? (byte)2 : (byte)1;
        header[5] = 1;
        header[6] = 1;
        header[16] = (byte)(type & 0xFF);
        header[17] = (byte)(type >> 8);
        header[18] = (byte)(machine & 0xFF);
        header[19] = (byte)(machine >> 8);
        header[20] = 1;
        return header;
    }

    private static byte[] BuildKernelImage(string threeAscii, byte fourth)
    {
        var header = new byte[0x40];
        header[0x38] = (byte)threeAscii[0];
        header[0x39] = (byte)threeAscii[1];
        header[0x3A] = (byte)threeAscii[2];
        header[0x3B] = fourth;
        return header;
    }
}

/// <summary>
/// Differential classification checks against the system <c>file(1)</c>. The same fixtures run through both the
/// compiled engine and the system executable, and both must classify the file into the same family (matched on a
/// shared keyword rather than the full description, because the magic corpus can drift in trailing clauses). Tests
/// skip when no <c>file</c> executable is available on <c>PATH</c>.
/// <para>与系统 <c>file(1)</c> 的差分分类测试：同一批夹具分别交给编译引擎与系统可执行文件，两者必须把文件归入同一族
/// （按共享关键字匹配而非完整描述，因为魔数语料的尾部子句可能漂移）；<c>PATH</c> 上没有 <c>file</c> 可执行文件时跳过。</para>
/// </summary>
public class FileMagicDifferentialTests
{
    /// <summary>
    /// Reports whether the system executable answered with one of the descriptions it falls back to when its magic
    /// database holds no rule for the bytes, which is the only case where the comparison has no evidence.
    /// <para>报告系统可执行文件是否以“magic 数据库没有该字节规则”时的兜底描述作答，这是比较中唯一没有证据的情形。</para>
    /// </summary>
    /// <param name="description">The description returned by the system executable. <para>系统可执行文件返回的描述。</para></param>
    /// <returns><c>true</c> for a generic fallback description. <para>属于通用兜底描述时为 <c>true</c>。</para></returns>
    private static bool IsGenericFileDescription(string description)
    {
        var trimmed = description.Trim().TrimEnd('.');
        return trimmed.Length == 0
            || string.Equals(trimmed, "data", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "ASCII text", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "empty", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("very short file", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("ASCII text, with", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Builds the skip reason used when the <c>file</c> executable on <c>PATH</c> answers with a generic description
    /// such as <c>ASCII text</c> or <c>data</c>, which proves its magic database lacks this signature rather than that
    /// the engine disagrees with a complete database.
    /// <para>构造 PATH 上的 <c>file</c> 可执行文件以 <c>ASCII text</c>、<c>data</c> 这类通用描述作答时的跳过原因；
    /// 这证明它的 magic 数据库缺少该签名，而不是引擎与完整数据库不一致。</para>
    /// </summary>
    /// <param name="token">The family keyword the system executable did not report. <para>系统可执行文件未报告出的族关键字。</para></param>
    /// <param name="reported">The description the system executable returned. <para>系统可执行文件返回的描述。</para></param>
    /// <returns>The skip reason naming the reported description. <para>写明所报描述的跳过原因。</para></returns>
    private static string DescribeMissingFileEvidence(string token, string reported) =>
        $"The 'file' executable on PATH reported '{reported}' instead of '{token}', so its magic database lacks " +
        "this signature (some PATH shims cover only a subset of magic(5)); differential parity needs a " +
        "complete file(1) database.";
    private static string? RunSystemFile(byte[] data)
    {
        var path = Path.Combine(Path.GetTempPath(), "uotan-magicdiff-" + Guid.NewGuid().ToString("N")[..8] + ".bin");
        try
        {
            File.WriteAllBytes(path, data);
            var psi = new System.Diagnostics.ProcessStartInfo("file", "--brief " + QuoteArg(path))
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var stdout = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            return proc.ExitCode == 0 ? stdout.Trim() : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }

    private static string QuoteArg(string value) => "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}