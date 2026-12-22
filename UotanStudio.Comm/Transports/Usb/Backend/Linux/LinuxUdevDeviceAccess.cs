using System.Diagnostics;

namespace UotanStudio.Comm.Transports.Usb.Backend.Linux;

/// <summary>
/// The outcome of one Linux udev-rule step: the elevated child succeeded, the authorization was declined or
/// unavailable, or the step failed for another reason.
/// <para>一次 Linux udev 规则操作的结局：提权子进程成功、授权被拒绝或不可用，或步骤因其他原因失败。</para>
/// </summary>
public enum LinuxDeviceAccessStatus
{
    /// <summary>The configuration was applied. <para>配置已生效。</para></summary>
    Succeeded,

    /// <summary>The elevated step needs an authorization that was not granted.
    /// <para>提权步骤需要的授权未获得。</para></summary>
    ElevationRequired,

    /// <summary>The step failed; see the message. <para>步骤失败；详见消息。</para></summary>
    Failed,
}

/// <summary>
/// The result of one Linux udev-rule step. <para>一次 Linux udev 规则操作的结果。</para>
/// </summary>
/// <param name="Status">The outcome. <para>结局。</para></param>
/// <param name="Message">The error tail or diagnostics text, when any. <para>错误尾部或诊断文本（如有）。</para></param>
public sealed record LinuxDeviceAccessResult(LinuxDeviceAccessStatus Status, string? Message = null);

/// <summary>
/// Delegate that runs one shell script with elevated privileges in a separate child process and reports the
/// outcome. The calling process never elevates itself; the launcher owns how the privilege prompt is presented
/// (<c>pkexec</c> for graphical sessions is the default, and tests may inject a headless runner).
/// <para>以独立子进程执行一段提权 shell 脚本并上报结果的委托。调用方进程自身绝不提权；启动器决定提权提示的
/// 呈现方式（图形会话默认 <c>pkexec</c>，测试可注入无界面运行器）。</para>
/// </summary>
/// <param name="script">The shell script to run elevated.<para>要提权执行的 shell 脚本。</para></param>
/// <returns>The operation result mapped from the child's exit state.
/// <para>由子进程退出状态映射出的操作结果。</para></returns>
public delegate LinuxDeviceAccessResult ElevatedScriptRunner(string script);

/// <summary>
/// Owns the single udev rule file UotanStudio installs on Linux. The rule grants every local user read/write
/// access to this application's download and bootrom USB ports and clears their <c>MODALIAS</c>, so no claiming
/// serial driver is requested automatically. Installation and removal both happen inside one elevated child
/// process launched by <c>pkexec</c>, or by <c>/bin/sh</c> directly when the process already runs as root;
/// the host only reads the canonical rule text, checks whether the installed file still matches it, and maps the
/// child's exit state. There are no per-device rules: one install covers every supported port, and the USB tree
/// and settings card own the install/remove actions.
/// <para>持有 UotanStudio 在 Linux 上安装的唯一 udev 规则文件。该规则授予所有本地用户对本应用下载与启动 USB
/// 端口的读写权限并清空其 <c>MODALIAS</c>，避免自动请求抢占型串口驱动。安装与移除都在 <c>pkexec</c> 启动的单个
/// 提权子进程内完成；进程已以 root 运行时直接由 <c>/bin/sh</c> 执行。宿主只读取规范规则文本、检查已安装文件是否
/// 与其一致，并映射子进程退出状态。不存在按设备规则：一次安装覆盖全部支持的端口，USB 树与设置页卡片负责安装与移除。</para>
/// </summary>
public static class LinuxUdevDeviceAccess
{
    /// <summary>The name of the udev rule file this class installs.
    /// <para>本类安装的 udev 规则文件名。</para></summary>
    public const string RuleFileName = "51-uotan.rules";

    /// <summary>The absolute path of the installed rule file.
    /// <para>已安装规则文件的绝对路径。</para></summary>
    public const string RulePath = "/etc/udev/rules.d/51-uotan.rules";

    /// <summary>The manifest resource name of the canonical rule shipped in this assembly.
    /// <para>程序集中随包的规范规则所对应的清单资源名。</para></summary>
    private const string RuleResourceName = "UotanStudio.Comm.Transports.Usb.Backend.Linux.51-uotan.rules";

    /// <summary>The absolute paths checked before falling back to <c>PATH</c> for <c>pkexec</c>.
    /// <para>在回退到 <c>PATH</c> 之前依次检查的 <c>pkexec</c> 绝对路径。</para></summary>
    private static readonly string[] PkExecCandidates =
    [
        "/usr/bin/pkexec",
        "/bin/pkexec",
        "/usr/local/bin/pkexec"
    ];

    /// <summary>The cached canonical rule text. <para>缓存的规范规则文本。</para></summary>
    private static string? _ruleContent;

    /// <summary>
    /// Gets the canonical rule text shipped with this build. The embedded resource is the single source of truth
    /// for both the installed file and the installed-state check, so an edited or stale rule never counts as
    /// installed.
    /// <para>获取随本构建分发的规范规则文本。内嵌资源同时是已安装文件与安装状态检查的唯一来源，因此被手工修改或
    /// 过期的规则不会被判定为已安装。</para>
    /// </summary>
    /// <value>The rule file contents as UTF-8 text. <para>规则文件的 UTF-8 文本内容。</para></value>
    /// <exception cref="InvalidDataException">The embedded resource is missing.
    /// <para>内嵌资源缺失。</para></exception>
    public static string RuleContent => _ruleContent ??= LoadRuleContent();

    /// <summary>
    /// Reports whether the canonical rule is currently installed, by comparing the installed file with the
    /// embedded text. The check is read-only, needs no elevation, and reports <see langword="false"/> outside
    /// Linux or when the file cannot be read.
    /// <para>通过把已安装文件与内嵌文本比较来报告规范规则当前是否已安装。检查只读、无需提权；Linux 之外或文件
    /// 无法读取时返回 <see langword="false"/>。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the installed file matches the shipped rule.
    /// <para>已安装文件与随包规则一致时为 <see langword="true"/>。</para></returns>
    public static bool IsInstalled()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            return File.Exists(RulePath) &&
                string.Equals(Normalize(File.ReadAllText(RulePath)), Normalize(RuleContent), StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Installs the canonical rule: the elevated child writes the embedded text to the udev rules directory and
    /// reloads and re-triggers udev so the rule applies to devices that are already plugged in.
    /// <para>安装规范规则：提权子进程把内嵌文本写入 udev 规则目录，并重新加载与触发 udev，使规则对已插入的设备
    /// 立即生效。</para>
    /// </summary>
    /// <param name="elevatedRunner">An optional launcher override for headless or test environments; the default
    /// invokes <c>pkexec</c>. <para>可选的运行器覆盖，供无界面或测试环境使用；默认调用 <c>pkexec</c>。</para></param>
    /// <returns>The operation result; never throws. <para>操作结果；绝不抛出。</para></returns>
    public static LinuxDeviceAccessResult Install(ElevatedScriptRunner? elevatedRunner = null)
    {
        var script = FormattableString.Invariant($"""
            set -e
            cat > {RulePath} <<'UOTAN_RULE'
            {RuleContent.TrimEnd()}
            UOTAN_RULE
            udevadm control --reload-rules
            udevadm trigger
            """);
        return RunElevated(script, elevatedRunner);
    }

    /// <summary>
    /// Removes the rule again and re-applies udev, so the kernel returns to its original permissions and driver
    /// selection for these ports. Everything runs inside one elevated child process.
    /// <para>移除规则并重新应用 udev，使内核恢复这些端口原有的权限与驱动选择。所有操作都在单个提权子进程内完成。</para>
    /// </summary>
    /// <param name="elevatedRunner">An optional launcher override for headless or test environments; the default
    /// invokes <c>pkexec</c>. <para>可选的运行器覆盖，供无界面或测试环境使用；默认调用 <c>pkexec</c>。</para></param>
    /// <returns>The operation result; never throws. <para>操作结果；绝不抛出。</para></returns>
    public static LinuxDeviceAccessResult Uninstall(ElevatedScriptRunner? elevatedRunner = null)
    {
        var script = FormattableString.Invariant($"""
            set -e
            rm -f {RulePath}
            udevadm control --reload-rules
            udevadm trigger
            """);
        return RunElevated(script, elevatedRunner);
    }

    /// <summary>
    /// Gets whether the rule installation can actually run on this Linux system: either a <c>pkexec</c>
    /// launcher is discoverable or the process already has root privileges.
    /// <para>获取当前 Linux 系统能否实际执行规则安装：能找到 <c>pkexec</c> 提权启动器，或进程本身已具备 root 权限。</para>
    /// </summary>
    /// <value><see langword="true"/> on Linux when <c>pkexec</c> is available or the effective user is root.
    /// <para>Linux 上可用 <c>pkexec</c> 或有效用户为 root 时为 <see langword="true"/>。</para></value>
    public static bool IsLauncherAvailable => OperatingSystem.IsLinux() &&
        (ResolveElevationLauncher() is not null || IsRoot());

    private static string LoadRuleContent()
    {
        using var stream = typeof(LinuxUdevDeviceAccess).Assembly.GetManifestResourceStream(RuleResourceName)
            ?? throw new InvalidDataException($"Embedded udev rule '{RuleResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd();

    private static LinuxDeviceAccessResult RunElevated(string script, ElevatedScriptRunner? elevatedRunner)
    {
        try
        {
            return elevatedRunner is not null
                ? elevatedRunner(script)
                : RunPkExec(script);
        }
        catch (Exception ex)
        {
            return new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Failed, ex.Message);
        }
    }

    private static LinuxDeviceAccessResult RunPkExec(string script)
    {
        var launcher = ResolveElevationLauncher();
        var start = new ProcessStartInfo
        {
            FileName = launcher ?? "/bin/sh",
            UseShellExecute = false,
            RedirectStandardError = true,
        };
        if (launcher is not null)
        {
            start.ArgumentList.Add("/bin/sh");
        }

        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        using var process = Process.Start(start);
        if (process is null)
        {
            return new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Failed,
                launcher is null ? "Elevated shell could not be started." : "pkexec could not be started.");
        }

        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode switch
        {
            0 => new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Succeeded),
            126 or 127 => new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.ElevationRequired, stderr),
            _ => new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Failed, stderr),
        };
    }

    private static string? ResolveElevationLauncher()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        foreach (var candidate in PkExecCandidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (path is null)
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (directory.Length == 0)
            {
                continue;
            }

            string candidate;
            try
            {
                candidate = Path.Combine(directory, "pkexec");
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool IsRoot()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
            {
                if (!line.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    continue;
                }

                var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                return fields.Length >= 3 && string.Equals(fields[2], "0", StringComparison.Ordinal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return false;
    }
}