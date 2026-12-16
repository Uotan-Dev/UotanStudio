namespace UotanStudio.Firmware.Formats.DeviceTree;

/// <summary>
/// Reverse preprocessing: given a DTS whose content was inlined from an existing DTSI, rewrite the DTS so the
/// shared contribution is pulled back into one <c>#include</c> directive while board-level leftovers stay in the DTS.
/// <para>反向预处理：给定一份内联了既有 DTSI 内容的 DTS，把该 DTSI 的贡献还原为一条 <c>#include</c> 指令，
/// 板级残余内容保留在 DTS 中。</para>
/// </summary>
/// <remarks>
/// The result is canonical DTS text (comments and original layout are not preserved). When
/// <see cref="DtsIncludeHoistOptions.VerifyRoundTrip"/> is enabled the merged text is re-preprocessed and compared
/// with the input tree, so a verified result compiles to the same device tree; exact DTB byte identity additionally
/// requires that the DTSI contribution occupies the original document order (the standard include-at-top layout).
/// <para>结果是规范 DTS 文本（不保留注释与原始排版）。启用 <see cref="DtsIncludeHoistOptions.VerifyRoundTrip"/> 时，
/// 合并文本会被重新预处理并与输入树比较，因此验证通过即可编译出同一设备树；要得到逐字节相同的 DTB，
/// 还要求 DTSI 贡献原本位于文档顺序的前部（标准的“顶部 include”布局）。</para>
/// </remarks>
public static class DtsIncludeHoister
{
    private const string MemorySourceName = "<dts>";

    /// <summary>Rewrites in-memory DTS text so content covered by the given DTSI becomes an include directive.
    /// <para>重写内存中的 DTS 文本，使给定 DTSI 覆盖的内容变为 include 指令。</para>
    /// </summary>
    /// <param name="dtsText">DTS source text, with or without preprocessing directives.<para>DTS 源文本，可含预处理指令。</para></param>
    /// <param name="options">Hoisting options; <see cref="DtsIncludeHoistOptions.DtsiPath"/> is required.<para>外提选项；<see cref="DtsIncludeHoistOptions.DtsiPath"/> 必填。</para></param>
    /// <returns>The rewritten text plus the hoisted paths and verification state.<para>重写后的文本、外提路径与验证状态。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="dtsText"/> or <paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="dtsText"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The DTSI path is empty or whitespace.
    /// <para>DTSI 路径为空或空白。</para></exception>
    /// <exception cref="FileNotFoundException">The DTSI file does not exist.
    /// <para>DTSI 文件不存在。</para></exception>
    public static DtsIncludeHoistResult Hoist(string dtsText, DtsIncludeHoistOptions options)
    {
        if (dtsText is null)
        {
            throw new ArgumentNullException(nameof(dtsText));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        return HoistCore(dtsText, MemorySourceName, null, options);
    }

    /// <summary>Reads a DTS file and rewrites it so content covered by the given DTSI becomes an include directive.
    /// <para>读取 DTS 文件并重写，使给定 DTSI 覆盖的内容变为 include 指令。</para>
    /// </summary>
    /// <param name="dtsPath">Path of the DTS file to rewrite; its directory becomes the default include base.<para>要重写的 DTS 文件路径；其目录作为默认包含基准。</para></param>
    /// <param name="options">Hoisting options; <see cref="DtsIncludeHoistOptions.DtsiPath"/> is required.<para>外提选项；<see cref="DtsIncludeHoistOptions.DtsiPath"/> 必填。</para></param>
    /// <returns>The rewritten text plus the hoisted paths and verification state.<para>重写后的文本、外提路径与验证状态。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="dtsPath"/> or <paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="dtsPath"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException">The DTS path is empty or whitespace.
    /// <para>DTS 路径为空或空白。</para></exception>
    /// <exception cref="FileNotFoundException">The DTS or DTSI file does not exist.
    /// <para>DTS 或 DTSI 文件不存在。</para></exception>
    public static DtsIncludeHoistResult HoistFile(string dtsPath, DtsIncludeHoistOptions options)
    {
        if (dtsPath is null)
        {
            throw new ArgumentNullException(nameof(dtsPath));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        if (string.IsNullOrWhiteSpace(dtsPath))
        {
            throw new ArgumentException("A DTS file path is required.", nameof(dtsPath));
        }

        var fullDtsPath = Path.GetFullPath(dtsPath);
        if (!File.Exists(fullDtsPath))
        {
            throw new FileNotFoundException("The DTS file does not exist.", fullDtsPath);
        }

        return HoistCore(File.ReadAllText(fullDtsPath), fullDtsPath, Path.GetDirectoryName(fullDtsPath), options);
    }

    private static DtsIncludeHoistResult HoistCore(
        string dtsText,
        string sourceName,
        string? defaultBaseDirectory,
        DtsIncludeHoistOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.DtsiPath))
        {
            throw new ArgumentException("A DTSI path is required.", nameof(options));
        }

        var diagnostics = new List<DtsPreprocessDiagnostic>();
        var dtsiFullPath = Path.GetFullPath(options.DtsiPath);
        if (!File.Exists(dtsiFullPath))
        {
            throw new FileNotFoundException("The DTSI file does not exist.", dtsiFullPath);
        }

        var dtsiDirectory = Path.GetDirectoryName(dtsiFullPath) ?? Directory.GetCurrentDirectory();
        var baseDirectory = options.BaseDirectory is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : defaultBaseDirectory is { Length: > 0 } fallback
                ? Path.GetFullPath(fallback)
                : dtsiDirectory;
        var sourcePath = Path.Combine(baseDirectory, "__dts_hoist_source.dts");

        var dtsiProcessed = Preprocess(File.ReadAllText(dtsiFullPath), dtsiFullPath, options, diagnostics);
        if (dtsiProcessed.HasErrors)
        {
            return Unchanged(dtsText, dtsiFullPath, diagnostics, "The DTSI could not be preprocessed.");
        }

        var dtsiTree = ParseTree(dtsiProcessed.Text, dtsiFullPath, diagnostics);
        if (dtsiTree is null)
        {
            return Unchanged(dtsText, dtsiFullPath, diagnostics, "The DTSI could not be parsed.");
        }

        var targetProcessed = Preprocess(dtsText, sourcePath, options, diagnostics);
        var targetTree = ParseTree(targetProcessed.Text, sourceName, diagnostics);
        if (targetTree is null)
        {
            return Unchanged(dtsText, dtsiFullPath, diagnostics, "The DTS could not be parsed.");
        }

        if (!ContributionCovered(dtsiTree.Root, targetTree.Root, dtsiTree, targetTree, string.Empty, out var coverageFailure))
        {
            diagnostics.Add(new DtsPreprocessDiagnostic(sourceName, 1, 1, DtsPreprocessSeverity.Error, coverageFailure));
            return Unchanged(dtsText, dtsiFullPath, diagnostics, coverageFailure);
        }

        var hoistedRootProperties = new List<string>();
        var residualRoot = new DeviceTreeNode(string.Empty);
        foreach (var property in targetTree.Root.Properties)
        {
            var covered = dtsiTree.Root.FindProperty(property.Name);
            if (options.HoistRootProperties && covered is not null)
            {
                hoistedRootProperties.Add(property.Name);
                if (!ValuesEquivalent(dtsiTree, covered, targetTree, property, "/", property.Name))
                {
                    residualRoot.AddProperty(property.Name, property.Value);
                }

                continue;
            }

            residualRoot.AddProperty(property.Name, property.Value);
        }

        var hoistedNodes = new List<string>();
        foreach (var child in targetTree.Root.Children)
        {
            var covered = dtsiTree.Root.FindChild(child.Name);
            if (covered is null)
            {
                residualRoot.AddChildNode(Clone(child));
                continue;
            }

            var childResidual = Subtract(child, covered, dtsiTree, targetTree, "/" + child.Name, hoistedNodes);
            if (childResidual.Properties.Count > 0 || childResidual.Children.Count > 0)
            {
                residualRoot.AddChildNode(childResidual);
            }
        }

        var residualTree = new DeviceTree { BootCpuId = targetTree.BootCpuId, Version = targetTree.Version };
        foreach (var property in residualRoot.Properties)
        {
            residualTree.Root.AddProperty(property.Name, property.Value);
        }

        foreach (var child in residualRoot.Children)
        {
            residualTree.Root.AddChildNode(Clone(child));
        }

        foreach (var reservation in targetTree.MemoryReservations)
        {
            residualTree.MemoryReservations.Add(reservation);
        }

        var operand = options.IncludeOperand is { Length: > 0 } explicitOperand
            ? explicitOperand
            : Path.GetFileName(dtsiFullPath);
        var includeLine = options.UseAngleBrackets ? $"#include <{operand}>" : $"#include \"{operand}\"";
        var writer = new DtsWriter(options.WriteOptions)
        {
            PropertyReferences = targetTree.References
        };
        var residualText = writer.Write(residualTree);
        var includeFirst = includeLine + "\n\n" + residualText;
        var residualFirst = residualText + "\n" + includeLine;

        TopmostOnly(hoistedNodes);
        if (!options.VerifyRoundTrip)
        {
            return new DtsIncludeHoistResult(includeFirst, dtsiFullPath, hoistedNodes, hoistedRootProperties, diagnostics, false, false, null);
        }

        var candidates = new[] { includeFirst, residualFirst };
        string? lastFailure = null;
        foreach (var candidate in candidates)
        {
            var mergedText = dtsiProcessed.Text + "\n" + residualText;
            var mergedTree = ParseTree(Preprocess(mergedText, sourcePath, options, new List<DtsPreprocessDiagnostic>()).Text, sourceName, new List<DtsPreprocessDiagnostic>());
            if (mergedTree is null)
            {
                lastFailure = "The merged text could not be parsed.";
                continue;
            }

            if (TreesEquivalent(targetTree, mergedTree, out var difference))
            {
                if (candidate == residualFirst)
                {
                    diagnostics.Add(new DtsPreprocessDiagnostic(sourceName, 1, 1, DtsPreprocessSeverity.Warning, "The include directive had to be placed after the residual block to preserve node order."));
                }

                var exact = TreesExact(targetTree, mergedTree, out _);
                return new DtsIncludeHoistResult(candidate, dtsiFullPath, hoistedNodes, hoistedRootProperties, diagnostics, true, exact, null);
            }

            lastFailure = difference;
        }

        diagnostics.Add(new DtsPreprocessDiagnostic(sourceName, 1, 1, DtsPreprocessSeverity.Error, "Verification failed: " + lastFailure));
        return new DtsIncludeHoistResult(includeFirst, dtsiFullPath, hoistedNodes, hoistedRootProperties, diagnostics, false, false, lastFailure);
    }

    private static DtsIncludeHoistResult Unchanged(string dtsText, string dtsiPath, List<DtsPreprocessDiagnostic> diagnostics, string reason)
        => new(dtsText, dtsiPath, [], [], diagnostics, false, false, reason);

    private static DtsPreprocessResult Preprocess(
        string text,
        string sourcePath,
        DtsIncludeHoistOptions options,
        List<DtsPreprocessDiagnostic> diagnostics)
    {
        var preprocessOptions = new DtsPreprocessOptions();
        foreach (var pair in options.Defines)
        {
            preprocessOptions.Defines[pair.Key] = pair.Value;
        }

        foreach (var path in options.IncludePaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                preprocessOptions.IncludePaths.Add(path);
            }
        }

        var directory = Path.GetDirectoryName(sourcePath);
        if (!string.IsNullOrEmpty(directory))
        {
            preprocessOptions.IncludePaths.Add(directory);
        }

        preprocessOptions.BaseDirectory = directory;
        var result = new DtsPreprocessor(preprocessOptions).Preprocess(text, sourcePath);
        diagnostics.AddRange(result.Diagnostics);
        return result;
    }

    private static DeviceTree? ParseTree(string text, string sourceName, List<DtsPreprocessDiagnostic> diagnostics)
    {
        var parsed = DtsFormat.Parse(text);
        foreach (var error in parsed.Errors)
        {
            diagnostics.Add(new DtsPreprocessDiagnostic(sourceName, error.Line, error.Column, MapSeverity(error), error.Message));
        }

        return parsed.Tree;
    }

    private static DtsPreprocessSeverity MapSeverity(DtsParseError error) => error.Severity switch
    {
        DtsParseErrorSeverity.Warning => DtsPreprocessSeverity.Warning,
        DtsParseErrorSeverity.Fatal => DtsPreprocessSeverity.Fatal,
        _ => DtsPreprocessSeverity.Error
    };

    private static bool ContributionCovered(
        DeviceTreeNode contribution,
        DeviceTreeNode target,
        DeviceTree contributionTree,
        DeviceTree targetTree,
        string path,
        out string failure)
    {
        foreach (var property in contribution.Properties)
        {
            if (IsAutoPhandle(property.Name))
            {
                continue;
            }

            var counterpart = target.FindProperty(property.Name);
            if (counterpart is null)
            {
                failure = $"The DTSI contributes property '{property.Name}' at '{Describe(path)}' that the DTS does not contain.";
                return false;
            }
        }

        foreach (var child in contribution.Children)
        {
            var counterpart = target.FindChild(child.Name);
            if (counterpart is null)
            {
                failure = $"The DTSI contributes node '{child.Name}' at '{Describe(path)}' that the DTS does not contain.";
                return false;
            }

            if (!ContributionCovered(child, counterpart, contributionTree, targetTree, path + "/" + child.Name, out failure))
            {
                return false;
            }
        }

        failure = string.Empty;
        return true;
    }

    private static DeviceTreeNode Subtract(
        DeviceTreeNode target,
        DeviceTreeNode contribution,
        DeviceTree contributionTree,
        DeviceTree targetTree,
        string path,
        List<string> hoistedNodes)
    {
        var residual = new DeviceTreeNode(target.Name);
        foreach (var property in target.Properties)
        {
            if (IsAutoPhandle(property.Name))
            {
                continue;
            }

            var covered = contribution.FindProperty(property.Name);
            if (covered is not null && ValuesEquivalent(contributionTree, covered, targetTree, property, path, property.Name))
            {
                continue;
            }

            residual.AddProperty(property.Name, property.Value);
        }

        foreach (var child in target.Children)
        {
            var covered = contribution.FindChild(child.Name);
            if (covered is null)
            {
                residual.AddChildNode(Clone(child));
                continue;
            }

            var childResidual = Subtract(child, covered, contributionTree, targetTree, path + "/" + child.Name, hoistedNodes);
            if (childResidual.Properties.Count > 0 || childResidual.Children.Count > 0)
            {
                residual.AddChildNode(childResidual);
            }
        }

        if (residual.Properties.Count == 0 && residual.Children.Count == 0)
        {
            hoistedNodes.Add(path);
        }

        return residual;
    }

    private static void TopmostOnly(List<string> paths)
    {
        var removed = new List<string>();
        foreach (var candidate in paths)
        {
            foreach (var other in paths)
            {
                if (!string.Equals(candidate, other, StringComparison.Ordinal)
                    && candidate.StartsWith(other + "/", StringComparison.Ordinal))
                {
                    removed.Add(candidate);
                    break;
                }
            }
        }

        foreach (var path in removed)
        {
            paths.Remove(path);
        }
    }

    private static bool IsAutoPhandle(string propertyName)
        => propertyName is "phandle" or "linux,phandle";

    private static bool ValuesEquivalent(
        DeviceTree leftTree,
        DeviceTreeProperty left,
        DeviceTree rightTree,
        DeviceTreeProperty right,
        string nodePath,
        string propertyName)
    {
        var leftValue = left.Value;
        var rightValue = right.Value;
        if (leftValue.Length != rightValue.Length)
        {
            return false;
        }

        var index = 0;
        for (; index + 4 <= leftValue.Length; index += 4)
        {
            var hasLeft = leftTree.References.TryGetValue((nodePath, propertyName, index), out var leftReference);
            var hasRight = rightTree.References.TryGetValue((nodePath, propertyName, index), out var rightReference);
            if (hasLeft || hasRight)
            {
                if (!hasLeft || !hasRight || !string.Equals(leftReference, rightReference, StringComparison.Ordinal))
                {
                    return false;
                }

                continue;
            }

            if (!leftValue.Slice(index, 4).SequenceEqual(rightValue.Slice(index, 4)))
            {
                return false;
            }
        }

        for (; index < leftValue.Length; index++)
        {
            if (leftValue[index] != rightValue[index])
            {
                return false;
            }
        }

        return true;
    }

    private static DeviceTreeNode Clone(DeviceTreeNode node)
    {
        var clone = new DeviceTreeNode(node.Name);
        foreach (var property in node.Properties)
        {
            clone.AddProperty(property.Name, property.Value);
        }

        foreach (var child in node.Children)
        {
            clone.AddChildNode(Clone(child));
        }

        return clone;
    }

    private static bool TreesEquivalent(DeviceTree left, DeviceTree right, out string? difference)
        => CompareTrees(left, right, referenceAware: true, out difference);

    private static bool TreesExact(DeviceTree left, DeviceTree right, out string? difference)
        => CompareTrees(left, right, referenceAware: false, out difference);

    private static bool CompareTrees(DeviceTree left, DeviceTree right, bool referenceAware, out string? difference)
    {
        if (left.BootCpuId != right.BootCpuId)
        {
            difference = $"boot_cpuid_phys differs: {left.BootCpuId} versus {right.BootCpuId}.";
            return false;
        }

        if (left.Version != right.Version)
        {
            difference = $"version differs: {left.Version} versus {right.Version}.";
            return false;
        }

        if (left.MemoryReservations.Count != right.MemoryReservations.Count)
        {
            difference = "memory reservation count differs.";
            return false;
        }

        for (var index = 0; index < left.MemoryReservations.Count; index++)
        {
            var leftReservation = left.MemoryReservations[index];
            var rightReservation = right.MemoryReservations[index];
            if (leftReservation.Address != rightReservation.Address || leftReservation.Size != rightReservation.Size)
            {
                difference = $"memory reservation #{index} differs.";
                return false;
            }
        }

        return CompareNodes(left.Root, right.Root, left, right, "/", referenceAware, out difference);
    }

    private static bool CompareNodes(
        DeviceTreeNode left,
        DeviceTreeNode right,
        DeviceTree leftTree,
        DeviceTree rightTree,
        string path,
        bool referenceAware,
        out string? difference)
    {
        if (!string.Equals(left.Name, right.Name, StringComparison.Ordinal))
        {
            difference = $"node name differs at '{path}': '{left.Name}' versus '{right.Name}'.";
            return false;
        }

        if (left.Properties.Count != right.Properties.Count)
        {
            difference = $"property count differs at '{path}'.";
            return false;
        }

        for (var index = 0; index < left.Properties.Count; index++)
        {
            var leftProperty = left.Properties[index];
            var rightProperty = right.Properties[index];
            if (!string.Equals(leftProperty.Name, rightProperty.Name, StringComparison.Ordinal))
            {
                difference = $"property name #{index} differs at '{path}'.";
                return false;
            }

            var equal = referenceAware
                ? ValuesEquivalent(leftTree, leftProperty, rightTree, rightProperty, path, leftProperty.Name)
                : leftProperty.Value.SequenceEqual(rightProperty.Value);
            if (!equal)
            {
                difference = $"property '#{leftProperty.Name}' differs at '{path}'.";
                return false;
            }
        }

        if (left.Children.Count != right.Children.Count)
        {
            difference = $"child count differs at '{path}'.";
            return false;
        }

        for (var index = 0; index < left.Children.Count; index++)
        {
            var childPath = path.TrimEnd('/') + "/" + left.Children[index].Name;
            if (!CompareNodes(left.Children[index], right.Children[index], leftTree, rightTree, childPath, referenceAware, out difference))
            {
                return false;
            }
        }

        difference = null;
        return true;
    }

    private static string Describe(string path) => path.Length == 0 ? "/" : path;
}