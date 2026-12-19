using System.IO.Compression;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core.IO;

namespace UotanStudio.Firmware.Formats.Apk.Signing;

/// <summary>
/// Signs a single APK or an XAPK/APKS container. A container is rewritten as a new ZIP whose every inner
/// <c>.apk</c> entry is signed with the supplied key material while all other entries keep their exact content.
/// <para>签署单个 APK 或 XAPK/APKS 容器。容器会被重写为新 ZIP：每个内层 <c>.apk</c> 条目用给定密钥材料重新签名，
/// 其余条目保持原内容逐字节不变。</para>
/// </summary>
public static class AndroidPackageSigner
{
    /// <summary>
    /// Signs an APK, XAPK or APKS package and writes the result atomically to <paramref name="outputPath"/>.
    /// <para>签署 APK、XAPK 或 APKS 包并把结果原子写入 <paramref name="outputPath"/>。</para>
    /// </summary>
    /// <param name="inputPath">Existing package path; the input file is never modified.
    /// <para>已存在的包路径；输入文件不会被修改。</para></param>
    /// <param name="outputPath">Destination path; an existing file is replaced only after the complete output is written, and parent directories are created as needed.
    /// <para>目标路径；仅在完整输出写出后替换既有文件，并按需创建父目录。</para></param>
    /// <param name="keyMaterial">Signing key and certificate chain supplied by the user.
    /// <para>用户提供的签名私钥与证书链。</para></param>
    /// <param name="options">Scheme selection, v3 SDK range, JAR signer name and stripping policy; <see langword="null"/> uses all defaults.
    /// <para>方案开关、v3 SDK 范围、JAR 签名名称与剥离策略；为 <see langword="null"/> 时全部采用默认值。</para></param>
    /// <param name="cancellationToken">Cancels between entries and while signing inner APKs; a cancelled run leaves the previous output untouched.
    /// <para>在条目之间与内层 APK 签名期间取消；取消时保持既有输出不动。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="inputPath"/>, <paramref name="outputPath"/> or <paramref name="keyMaterial"/> is <see langword="null"/>.
    /// <para><paramref name="inputPath"/>、<paramref name="outputPath"/> 或 <paramref name="keyMaterial"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="outputPath"/> is blank, equals the input path, or carries invalid signing options.
    /// <para><paramref name="outputPath"/> 为空白、与输入路径相同，或签名选项非法。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="inputPath"/> does not exist.
    /// <para><paramref name="inputPath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The input is not a recognized Android package, exceeds an archive or entry bound, or contains an unsafe archive entry name.
    /// <para>输入不是可识别的 Android 包，超出归档或条目上限，或包含不安全的条目名。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static void Sign(string inputPath, string outputPath, ApkSignerKeyMaterial keyMaterial, ApkSigningOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputPath);
        ArgumentNullException.ThrowIfNull(outputPath);
        ArgumentNullException.ThrowIfNull(keyMaterial);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("An output path must be provided.", nameof(outputPath));
        }
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException($"Android package not found: {inputPath}.", inputPath);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var kind = AndroidPackageParser.DetectKind(inputPath);
        if (kind == AndroidPackageKind.Apk)
        {
            ApkSigner.Sign(inputPath, outputPath, keyMaterial, options, cancellationToken);
            return;
        }
        if (kind == AndroidPackageKind.Aab)
        {
            SignAab(inputPath, outputPath, keyMaterial, options, cancellationToken);
            return;
        }
        if (kind is not (AndroidPackageKind.Xapk or AndroidPackageKind.Apks))
        {
            throw new InvalidDataException($"Unsupported Android package format: {inputPath}.");
        }

        var inputFullPath = Path.GetFullPath(inputPath);
        var outputFullPath = Path.GetFullPath(outputPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(inputFullPath, outputFullPath, comparison))
        {
            throw new ArgumentException("The input and output package paths must differ.", nameof(outputPath));
        }
        if (new FileInfo(inputFullPath).Length > AndroidPackageLimits.MaximumArchiveBytes)
        {
            throw new InvalidDataException($"Android package exceeds the {AndroidPackageLimits.MaximumArchiveBytes}-byte archive limit: {inputFullPath}.");
        }

        var directory = Path.GetDirectoryName(outputFullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
        var tempOuter = TempFileHelper.CreateAdjacentPath(outputFullPath);
        var innerInput = TempFileHelper.CreateScratchPath("uotan-apk-sign-inner", ".apk");
        var innerOutput = TempFileHelper.CreateScratchPath("uotan-apk-sign-output", ".apk");
        try
        {
            using (var inputArchive = ZipContainer.OpenRead(inputFullPath, AndroidPackageLimits.ReadOptions))
            using (var outputArchive = ZipContainer.Create(tempOuter))
            {
                foreach (var entry in inputArchive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (AndroidPackageEntries.IsDirectory(entry))
                    {
                        var normalizedDirectory = ZipContainer.NormalizeEntryPath(entry.FullName.TrimEnd('/')) + "/";
                        var target = outputArchive.CreateEntry(normalizedDirectory, CompressionLevel.NoCompression);
                        SetTimestamp(target, entry);
                        continue;
                    }

                    var entryName = ZipContainer.NormalizeEntryPath(entry.FullName);
                    if (AndroidPackageEntries.IsApk(entry))
                    {
                        AndroidPackageEntries.ExtractToFile(entry, innerInput, cancellationToken);
                        ApkSigner.Sign(innerInput, innerOutput, keyMaterial, options, cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        var target = outputArchive.CreateEntry(entryName, CompressionLevel.Optimal);
                        SetTimestamp(target, entry);
                        using var targetStream = target.Open();
                        using var signedStream = new FileStream(innerOutput, FileMode.Open, FileAccess.Read, FileShare.Read,
                            AndroidPackageLimits.CopyBufferBytes, FileOptions.SequentialScan);
                        var buffer = new byte[AndroidPackageLimits.CopyBufferBytes];
                        int read;
                        while ((read = signedStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            targetStream.Write(buffer, 0, read);
                        }
                    }
                    else
                    {
                        var target = outputArchive.CreateEntry(entryName, CompressionLevel.Optimal);
                        SetTimestamp(target, entry);
                        using var targetStream = target.Open();
                        AndroidPackageEntries.CopyEntryTo(entry, targetStream, cancellationToken);
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(tempOuter, outputFullPath);
        }
        catch
        {
            TempFileHelper.SafeDelete(tempOuter);
            throw;
        }
        finally
        {
            TempFileHelper.SafeDelete(innerInput);
            TempFileHelper.SafeDelete(innerOutput);
        }
    }

    private static void SetTimestamp(ZipArchiveEntry target, ZipArchiveEntry source)
    {
        var modified = source.LastWriteTime;
        if (modified.Year is >= 1980 and <= 2107)
        {
            target.LastWriteTime = modified;
        }
    }

    private static void SignAab(string inputPath, string outputPath, ApkSignerKeyMaterial keyMaterial, ApkSigningOptions? options, CancellationToken cancellationToken)
    {
        if (options is not null && !options.EnableV1)
        {
            throw new ArgumentException("Android App Bundle (AAB) requires JAR v1 signing; v1 must be enabled.", nameof(options));
        }
        var requested = options ?? new ApkSigningOptions();
        var v1Only = new ApkSigningOptions
        {
            EnableV1 = true,
            EnableV2 = false,
            EnableV3 = false,
            MinSdkVersion = requested.MinSdkVersion,
            V3MinSdk = requested.V3MinSdk,
            V3MaxSdk = requested.V3MaxSdk,
            SignerName = requested.SignerName,
            StripExistingSignatures = requested.StripExistingSignatures
        };
        ApkSigner.Sign(inputPath, outputPath, keyMaterial, v1Only, cancellationToken);
    }
}