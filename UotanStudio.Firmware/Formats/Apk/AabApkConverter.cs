using System.IO.Compression;
using System.Text;
using UotanStudio.Compress.Formats.Zip;
using UotanStudio.Core;
using UotanStudio.Core.IO;
using UotanStudio.Firmware.Formats.Aab;
using UotanStudio.Firmware.Formats.Apk.Signing;
using UotanStudio.Firmware.Formats.AXml;

namespace UotanStudio.Firmware.Formats.Apk;

/// <summary>
/// Converts an Android App Bundle into a per-module set of signed APK split files using only managed parsers,
/// converting proto XML manifests/resources and pruning resources for an optional device profile.
/// <para>只使用托管解析器把 Android App Bundle 转换为按模块划分的已签名 APK split 集，转换 proto XML 清单与资源表，
/// 并可按可选设备画像裁剪资源。</para>
/// </summary>
public static class AabApkConverter
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private const uint AndroidHasCodeAttributeId = 0x0101000c;

    /// <summary>
    /// Converts an existing AAB into one signed APK per module under <paramref name="outputDirectory"/>.
    /// <para>把现有 AAB 转换为 <paramref name="outputDirectory"/> 下每个模块一个已签名 APK。</para>
    /// </summary>
    /// <param name="aabPath">Existing AAB path; the input file is opened read-only and never modified.
    /// <para>已存在的 AAB 路径；输入文件仅以只读方式打开且不会被修改。</para></param>
    /// <param name="outputDirectory">Destination directory created on demand; generated files are named
    /// <c>&lt;package&gt;-base.apk</c> and <c>&lt;package&gt;-&lt;module&gt;.apk</c> with sanitized unique names.
    /// <para>按需创建的目标目录；生成文件命名为 <c>&lt;package&gt;-base.apk</c> 与 <c>&lt;package&gt;-&lt;module&gt;.apk</c>，名称净化且唯一。</para></param>
    /// <param name="deviceProfile">Device capabilities used to filter ABI libraries and prune resources; <see langword="null"/> or unknown dimensions keep everything.
    /// <para>用于过滤 ABI 库并裁剪资源的设备能力；为 <see langword="null"/> 或未知维度时全部保留。</para></param>
    /// <param name="signingKeyMaterial">User key material used to sign every generated split with the same certificate;
    /// <see langword="null"/> generates a temporary RSA-2048 key and certificate that are deleted after loading.
    /// <para>用于为所有生成 split 以同一证书签名的用户密钥材料；为 <see langword="null"/> 时生成临时 RSA-2048 密钥与证书，加载后删除。</para></param>
    /// <param name="cancellationToken">Cancels archive scanning, conversion, staging, packing and signing; on failure this call removes the outputs and temporary files it created.
    /// <para>取消归档扫描、转换、暂存、打包与签名；失败时清理本次调用产生的输出与临时文件。</para></param>
    /// <returns>Full paths of the signed split APKs, base split first; the list is empty only for an input without modules (which is rejected).
    /// <para>已签名 split APK 的全路径列表，base split 在首位；仅当输入没有任何模块（会被拒绝）时为空。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="aabPath"/> or <paramref name="outputDirectory"/> is <see langword="null"/>.
    /// <para><paramref name="aabPath"/> 或 <paramref name="outputDirectory"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="aabPath"/> or <paramref name="outputDirectory"/> is blank.
    /// <para><paramref name="aabPath"/> 或 <paramref name="outputDirectory"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="aabPath"/> does not exist.
    /// <para><paramref name="aabPath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The input is not an AAB, lacks the base module, exceeds an archive or entry bound, or contains invalid proto XML, resource table or archive entries.
    /// <para>输入不是 AAB、缺少 base 模块、超出归档或条目上限，或包含无效的 proto XML、资源表或归档条目。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已被触发。</para></exception>
    public static Task<IReadOnlyList<string>> ConvertAsync(string aabPath, string outputDirectory, AndroidDeviceProfile? deviceProfile = null, ApkSignerKeyMaterial? signingKeyMaterial = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(aabPath);
        ArgumentNullException.ThrowIfNull(outputDirectory);
        if (string.IsNullOrWhiteSpace(aabPath))
        {
            throw new ArgumentException("AAB path must not be blank.", nameof(aabPath));
        }
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new ArgumentException("Output directory must not be blank.", nameof(outputDirectory));
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(aabPath))
        {
            throw new FileNotFoundException($"Android App Bundle not found: {aabPath}.", aabPath);
        }
        if (AndroidPackageParser.DetectKind(aabPath) != AndroidPackageKind.Aab)
        {
            throw new InvalidDataException($"Not an Android App Bundle: {aabPath}.");
        }

        var result = ConvertCore(aabPath, Path.GetFullPath(outputDirectory), deviceProfile, signingKeyMaterial, cancellationToken);
        return Task.FromResult<IReadOnlyList<string>>(result);
    }

    private static List<string> ConvertCore(string aabPath, string outputDirectory, AndroidDeviceProfile? deviceProfile, ApkSignerKeyMaterial? signingKeyMaterial, CancellationToken cancellationToken)
    {
        var workDirectory = TempFileHelper.CreateScratchPath("uotan-aab-convert", ".tmp");
        Directory.CreateDirectory(workDirectory);
        var createdOutputs = new List<string>();
        ApkSignerKeyMaterial? generatedMaterial = null;
        try
        {
            ApkSignerKeyMaterial material;
            if (signingKeyMaterial is not null)
            {
                material = signingKeyMaterial;
            }
            else
            {
                cancellationToken.ThrowIfCancellationRequested();
                var keyDirectory = Path.Combine(workDirectory, "key");
                Directory.CreateDirectory(keyDirectory);
                var keyFiles = ApkSigningKeyGenerator.Generate(
                    new ApkSigningKeyOptions { CommonName = "UotanStudio AAB Install", KeyType = ApkSigningKeyType.Rsa2048 },
                    keyDirectory, "aab-install");
                generatedMaterial = ApkSignerKeyMaterial.Load(keyFiles.PrivateKeyPath, null, keyFiles.CertificatePath, null);
                TryDelete(keyFiles.PrivateKeyPath);
                TryDelete(keyFiles.CertificatePath);
                if (keyFiles.PfxPath is not null)
                {
                    TryDelete(keyFiles.PfxPath);
                }
                material = generatedMaterial;
            }

            using var archive = ZipContainer.OpenRead(aabPath, AndroidPackageLimits.ReadOptions);
            var moduleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (AndroidPackageEntries.IsDirectory(entry))
                {
                    continue;
                }
                var parts = entry.FullName.Split('/');
                if (parts.Length == 3
                    && parts[1].Equals("manifest", StringComparison.OrdinalIgnoreCase)
                    && parts[2].Equals("AndroidManifest.xml", StringComparison.OrdinalIgnoreCase)
                    && !IsIgnoredRootModule(parts[0]))
                {
                    moduleNames.Add(parts[0]);
                }
            }
            if (!moduleNames.Contains("base"))
            {
                throw new InvalidDataException("Android App Bundle is missing the base module.");
            }

            var groups = new Dictionary<string, List<ZipArchiveEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var moduleName in moduleNames)
            {
                groups[moduleName] = [];
            }
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (AndroidPackageEntries.IsDirectory(entry))
                {
                    continue;
                }
                var slash = entry.FullName.IndexOf('/');
                if (slash <= 0)
                {
                    continue;
                }
                var moduleName = entry.FullName[..slash];
                if (groups.TryGetValue(moduleName, out var list))
                {
                    list.Add(entry);
                }
            }

            var baseModuleName = groups.Keys.First(name => name.Equals("base", StringComparison.OrdinalIgnoreCase));
            var baseManifestEntry = FindManifestEntry(groups[baseModuleName]);
            if (baseManifestEntry is null)
            {
                throw new InvalidDataException("Android App Bundle is missing base/manifest/AndroidManifest.xml.");
            }
            var baseManifestProto = AndroidPackageEntries.ReadEntryBytes(baseManifestEntry, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken);
            var baseManifestBinary = ConvertManifest(baseManifestProto, HasDex(groups[baseModuleName]), cancellationToken, out var packageName);
            var packageComponent = SanitizeFileComponent(packageName, "bundle");

            var orderedModules = new List<string> { baseModuleName };
            orderedModules.AddRange(groups.Keys.Where(name => !name.Equals("base", StringComparison.OrdinalIgnoreCase)).OrderBy(name => name, StringComparer.Ordinal));
            var pruneOptions = BuildPruneOptions(deviceProfile);
            var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var results = new List<string>(orderedModules.Count);
            Directory.CreateDirectory(outputDirectory);

            for (var moduleIndex = 0; moduleIndex < orderedModules.Count; moduleIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var moduleName = orderedModules[moduleIndex];
                var moduleEntries = groups[moduleName];
                var stageDirectory = Path.Combine(workDirectory, "stage-" + moduleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(stageDirectory);
                var staged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var manifestBinary = ReferenceEquals(moduleName, baseModuleName) || moduleName.Equals("base", StringComparison.OrdinalIgnoreCase)
                    ? baseManifestBinary
                    : ConvertManifest(
                        AndroidPackageEntries.ReadEntryBytes(FindManifestEntry(moduleEntries)!, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken),
                        HasDex(moduleEntries), cancellationToken, out _);
                WriteStagedBytes(stageDirectory, staged, "AndroidManifest.xml", manifestBinary);

                AabResourceConversionResult? conversion = null;
                var resourcesEntry = moduleEntries.FirstOrDefault(entry => entry.FullName.Equals(moduleName + "/resources.pb", StringComparison.OrdinalIgnoreCase));
                if (resourcesEntry is not null)
                {
                    var resourcesBytes = AndroidPackageEntries.ReadEntryBytes(resourcesEntry, AndroidPackageLimits.MaximumAabResourceTableBytes, cancellationToken);
                    conversion = AabResourceTableConverter.Convert(resourcesBytes, pruneOptions, cancellationToken);
                    if (conversion.ArscBytes.Length > 0)
                    {
                        WriteStagedBytes(stageDirectory, staged, "resources.arsc", conversion.ArscBytes);
                    }
                }
                HashSet<string>? referencedFiles = null;
                HashSet<string>? protoXmlFiles = null;
                if (conversion is not null)
                {
                    referencedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in conversion.ReferencedFiles)
                    {
                        referencedFiles.Add(NormalizeResourcePath(file));
                    }
                    protoXmlFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in conversion.ProtoXmlFiles)
                    {
                        protoXmlFiles.Add(NormalizeResourcePath(file));
                    }
                }

                foreach (var entry in moduleEntries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var parts = entry.FullName.Split('/');
                    if (parts.Length < 3)
                    {
                        continue;
                    }
                    var category = parts[1];
                    if (category.Equals("manifest", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (category.Equals("res", StringComparison.OrdinalIgnoreCase))
                    {
                        var relative = NormalizeResourcePath(string.Join('/', parts, 1, parts.Length - 1));
                        if (referencedFiles is not null && !referencedFiles.Contains(relative))
                        {
                            continue;
                        }
                        if (protoXmlFiles?.Contains(relative) == true || relative.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        {
                            var bytes = AndroidPackageEntries.ReadEntryBytes(entry, AndroidPackageLimits.MaximumAabManifestBytes, cancellationToken);
                            if (AXmlParser.IsAxml(bytes))
                            {
                                WriteStagedBytes(stageDirectory, staged, relative, bytes);
                            }
                            else if (LooksLikeRawXml(bytes))
                            {
                                WriteStagedBytes(stageDirectory, staged, relative, bytes);
                            }
                            else if (protoXmlFiles?.Contains(relative) == true || LooksLikeProtoXml(bytes))
                            {
                                bytes = AabProtoXmlConverter.ConvertToBinaryXml(bytes, cancellationToken);
                                WriteStagedBytes(stageDirectory, staged, relative, bytes);
                            }
                            else
                            {
                                WriteStagedBytes(stageDirectory, staged, relative, bytes);
                            }
                        }
                        else
                        {
                            WriteStagedEntry(stageDirectory, staged, entry, relative, cancellationToken);
                        }
                        continue;
                    }
                    if (category.Equals("dex", StringComparison.OrdinalIgnoreCase))
                    {
                        if (parts.Length == 3 && parts[2].EndsWith(".dex", StringComparison.OrdinalIgnoreCase))
                        {
                            WriteStagedEntry(stageDirectory, staged, entry, parts[2], cancellationToken);
                        }
                        continue;
                    }
                    if (category.Equals("lib", StringComparison.OrdinalIgnoreCase))
                    {
                        if (parts.Length >= 4 && parts[2].Length > 0 && IsAbiAllowed(parts[2], deviceProfile))
                        {
                            WriteStagedEntry(stageDirectory, staged, entry, "lib/" + string.Join('/', parts, 2, parts.Length - 2), cancellationToken);
                        }
                        continue;
                    }
                    if (category.Equals("assets", StringComparison.OrdinalIgnoreCase))
                    {
                        WriteStagedEntry(stageDirectory, staged, entry, "assets/" + string.Join('/', parts, 2, parts.Length - 2), cancellationToken);
                        continue;
                    }
                    if (category.Equals("root", StringComparison.OrdinalIgnoreCase))
                    {
                        WriteStagedEntry(stageDirectory, staged, entry, string.Join('/', parts, 2, parts.Length - 2), cancellationToken);
                    }
                }

                var unsignedPath = Path.Combine(workDirectory, "unsigned-" + moduleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".apk");
                ApkRepacker.Repack(stageDirectory, unsignedPath, cancellationToken: cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var fileName = AllocateFileName(packageComponent, moduleName, usedFileNames);
                var finalPath = Path.Combine(outputDirectory, fileName);
                ApkSigner.Sign(unsignedPath, finalPath, material, null, cancellationToken);
                createdOutputs.Add(finalPath);
                results.Add(finalPath);
            }
            return results;
        }
        catch
        {
            foreach (var output in createdOutputs)
            {
                TryDelete(output);
            }
            throw;
        }
        finally
        {
            generatedMaterial?.Dispose();
            TryDeleteDirectory(workDirectory);
        }
    }

    private static byte[] ConvertManifest(byte[] protoXml, bool hasDex, CancellationToken cancellationToken, out string? packageName)
    {
        var binary = AabProtoXmlConverter.ConvertToBinaryXml(protoXml, cancellationToken);
        var document = AXmlParser.Parse(binary);
        packageName = GetAttributeValue(document, document.Root, "package", requireEmptyNamespace: true)
            ?? GetAttributeValue(document, document.Root, "package", requireEmptyNamespace: false);
        if (hasDex)
        {
            return binary;
        }
        var application = FindElement(document.Root, "application");
        if (application is null || application.Attributes.Any(attribute => attribute.Name.Equals("hasCode", StringComparison.Ordinal)))
        {
            return binary;
        }
        if (!document.Namespaces.Any(ns => string.Equals(ns.Uri, AndroidNamespace, StringComparison.Ordinal)))
        {
            document.Namespaces.Add(new AXmlNamespace { Prefix = "android", Uri = AndroidNamespace });
        }
        var hasCodeStringIndex = document.StringPool.Intern("hasCode");
        while (document.ResourceMap.Count <= hasCodeStringIndex)
        {
            document.ResourceMap.Add(0);
        }
        document.ResourceMap[hasCodeStringIndex] = AndroidHasCodeAttributeId;
        application.Attributes.Add(new AXmlAttribute
        {
            Namespace = AndroidNamespace,
            Name = "hasCode",
            RawValue = "false",
            ValueType = AXmlValueType.IntBoolean,
            ValueData = 0
        });
        return AXmlWriter.Write(document);
    }

    private static AXmlElement? FindElement(AXmlElement root, string name)
    {
        if (root.Name.Equals(name, StringComparison.Ordinal))
        {
            return root;
        }
        var stack = new Stack<AXmlElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (element.Name.Equals(name, StringComparison.Ordinal))
            {
                return element;
            }
            foreach (var child in element.Children)
            {
                stack.Push(child);
            }
        }
        return null;
    }

    private static string? GetAttributeValue(AXmlDocument document, AXmlElement element, string name, bool requireEmptyNamespace)
    {
        foreach (var attribute in element.Attributes)
        {
            if (!attribute.Name.Equals(name, StringComparison.Ordinal))
            {
                continue;
            }
            if (requireEmptyNamespace && !string.IsNullOrEmpty(attribute.Namespace))
            {
                continue;
            }
            return attribute.FormatValue(document.StringPool, document.ResourceMap);
        }
        return null;
    }

    private static AabResourcePruneOptions? BuildPruneOptions(AndroidDeviceProfile? deviceProfile)
    {
        if (deviceProfile is null)
        {
            return null;
        }
        if (deviceProfile.SdkVersion <= 0 && deviceProfile.DensityDpi <= 0 && deviceProfile.Languages.Count == 0)
        {
            return null;
        }
        return new AabResourcePruneOptions
        {
            SdkVersion = deviceProfile.SdkVersion > 0 ? deviceProfile.SdkVersion : 0,
            DensityDpi = deviceProfile.DensityDpi > 0 ? deviceProfile.DensityDpi : 0,
            Languages = deviceProfile.Languages
        };
    }

    private static ZipArchiveEntry? FindManifestEntry(IReadOnlyList<ZipArchiveEntry> entries)
    {
        foreach (var entry in entries)
        {
            var parts = entry.FullName.Split('/');
            if (parts.Length == 3
                && parts[1].Equals("manifest", StringComparison.OrdinalIgnoreCase)
                && parts[2].Equals("AndroidManifest.xml", StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }
        return null;
    }

    private static bool HasDex(IReadOnlyList<ZipArchiveEntry> entries)
    {
        foreach (var entry in entries)
        {
            var parts = entry.FullName.Split('/');
            if (parts.Length == 3
                && parts[1].Equals("dex", StringComparison.OrdinalIgnoreCase)
                && parts[2].EndsWith(".dex", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsAbiAllowed(string abi, AndroidDeviceProfile? deviceProfile)
    {
        if (deviceProfile is null || deviceProfile.SupportedAbis.Count == 0)
        {
            return true;
        }
        var normalized = NormalizeAbi(abi);
        foreach (var supported in deviceProfile.SupportedAbis)
        {
            if (string.Equals(supported, abi, StringComparison.OrdinalIgnoreCase) || NormalizeAbi(supported).Equals(normalized, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static string NormalizeAbi(string value)
        => value.Trim().Replace("-", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static string NormalizeResourcePath(string path)
    {
        var normalized = path.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }
        return normalized.TrimStart('/');
    }

    private static bool LooksLikeRawXml(byte[] bytes)
    {
        var index = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            index = 3;
        }
        while (index < bytes.Length && bytes[index] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            index++;
        }
        return index < bytes.Length && bytes[index] == (byte)'<';
    }

    private static bool LooksLikeProtoXml(byte[] bytes)
        => bytes.Length >= 2 && bytes[0] == 0x0A;

    private static bool IsIgnoredRootModule(string moduleName)
        => moduleName.Equals("BUNDLE-METADATA", StringComparison.OrdinalIgnoreCase)
            || moduleName.Equals("META-INF", StringComparison.OrdinalIgnoreCase);

    private static void WriteStagedBytes(string stageDirectory, HashSet<string> staged, string relativePath, byte[] content)
    {
        var target = ResolveStagedTarget(stageDirectory, staged, relativePath);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, AndroidPackageLimits.CopyBufferBytes, FileOptions.SequentialScan);
        output.Write(content);
    }

    private static void WriteStagedEntry(string stageDirectory, HashSet<string> staged, ZipArchiveEntry entry, string relativePath, CancellationToken cancellationToken)
    {
        var target = ResolveStagedTarget(stageDirectory, staged, relativePath);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, AndroidPackageLimits.CopyBufferBytes, FileOptions.SequentialScan);
        AndroidPackageEntries.CopyEntryTo(entry, output, cancellationToken);
    }

    private static string ResolveStagedTarget(string stageDirectory, HashSet<string> staged, string relativePath)
    {
        if (!staged.Add(relativePath))
        {
            throw new InvalidDataException($"Duplicate APK entry '{relativePath}' while converting an AAB module.");
        }
        var target = FileExtraction.ResolvePath(stageDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        return target;
    }

    private static string AllocateFileName(string packageComponent, string moduleName, HashSet<string> usedFileNames)
    {
        var moduleComponent = SanitizeFileComponent(moduleName, "module");
        var stem = packageComponent + "-" + moduleComponent;
        var candidate = stem + ".apk";
        var counter = 2;
        while (!usedFileNames.Add(candidate))
        {
            candidate = stem + "-" + counter.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".apk";
            counter++;
        }
        return candidate;
    }

    private static string SanitizeFileComponent(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }
        var builder = new StringBuilder(value.Length);
        foreach (var character in value.Trim())
        {
            if (char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')
            {
                builder.Append(character);
            }
            else
            {
                builder.Append('_');
            }
        }
        var result = builder.ToString().Trim('.', ' ');
        if (result.Length == 0 || result is "." or "..")
        {
            return fallback;
        }
        return result.Length > 100 ? result[..100] : result;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}