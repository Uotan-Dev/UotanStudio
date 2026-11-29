using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Verifies the single Linux udev rule: the shipped text covers the bootrom and download ports this client
/// classifies, and install/uninstall only hand a complete script to the elevated child runner.
/// <para>验证唯一的 Linux udev 规则：随包文本覆盖本客户端识别的启动与下载端口，安装与卸载只把完整脚本交给
/// 提权子进程运行器。</para>
/// </summary>
public sealed class LinuxUdevRuleTests
{
    [Fact]
    public void RuleContent_CoversSupportedBootromPorts()
    {
        var rule = LinuxUdevDeviceAccess.RuleContent;
        var pairs = new[]
        {
            "ATTR{idVendor}==\"05c6\", ATTR{idProduct}==\"9008\"",
            "ATTR{idVendor}==\"0e8d\", ATTR{idProduct}==\"2000\"",
            "ATTR{idVendor}==\"0fce\", ATTR{idProduct}==\"d1dd\"",
            "ATTR{idVendor}==\"1782\", ATTR{idProduct}==\"4d00\"",
            "ATTR{idVendor}==\"1f3a\", ATTR{idProduct}==\"efe8\"",
            "ATTR{idVendor}==\"361c\", ATTR{idProduct}==\"1001\"",
            "ATTR{idVendor}==\"0955\", ATTR{idProduct}==\"7140\"",
        };

        Assert.All(pairs, pair => Assert.Contains(pair, rule, StringComparison.Ordinal));
        Assert.Contains("ATTR{idVendor}==\"2207\", ATTR{idProduct}!=\"00??\"", rule, StringComparison.Ordinal);
        Assert.Contains("MODE:=\"0666\"", rule, StringComparison.Ordinal);
        Assert.Contains("ENV{MODALIAS}=\"\"", rule, StringComparison.Ordinal);
        Assert.DoesNotContain("51-uotan-device-", rule, StringComparison.Ordinal);
    }

    [Fact]
    public void Install_ScriptWritesCanonicalRuleAndReappliesUdev()
    {
        string? captured = null;
        ElevatedScriptRunner runner = script =>
        {
            captured = script;
            return new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Succeeded);
        };

        var result = LinuxUdevDeviceAccess.Install(runner);

        Assert.Equal(LinuxDeviceAccessStatus.Succeeded, result.Status);
        Assert.NotNull(captured);
        Assert.Contains($"cat > {LinuxUdevDeviceAccess.RulePath} <<'UOTAN_RULE'", captured, StringComparison.Ordinal);
        Assert.Contains(Text.FirstRuleLine(LinuxUdevDeviceAccess.RuleContent), captured, StringComparison.Ordinal);
        Assert.Contains("udevadm control --reload-rules", captured, StringComparison.Ordinal);
        Assert.Contains("udevadm trigger", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void Uninstall_ScriptRemovesRuleAndReappliesUdev()
    {
        string? captured = null;
        ElevatedScriptRunner runner = script =>
        {
            captured = script;
            return new LinuxDeviceAccessResult(LinuxDeviceAccessStatus.Succeeded);
        };

        var result = LinuxUdevDeviceAccess.Uninstall(runner);

        Assert.Equal(LinuxDeviceAccessStatus.Succeeded, result.Status);
        Assert.NotNull(captured);
        Assert.Contains($"rm -f {LinuxUdevDeviceAccess.RulePath}", captured, StringComparison.Ordinal);
        Assert.Contains("udevadm control --reload-rules", captured, StringComparison.Ordinal);
        Assert.Contains("udevadm trigger", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void Install_ElevationRequiredIsPropagated()
    {
        ElevatedScriptRunner runner = _ => new LinuxDeviceAccessResult(
            LinuxDeviceAccessStatus.ElevationRequired, "authorization declined");

        var result = LinuxUdevDeviceAccess.Install(runner);

        Assert.Equal(LinuxDeviceAccessStatus.ElevationRequired, result.Status);
        Assert.Equal("authorization declined", result.Message);
    }

    [Fact]
    public void Install_ThrowingRunnerIsReportedAsFailure()
    {
        ElevatedScriptRunner runner = _ => throw new InvalidOperationException("no launcher");

        var result = LinuxUdevDeviceAccess.Install(runner);

        Assert.Equal(LinuxDeviceAccessStatus.Failed, result.Status);
        Assert.Contains("no launcher", result.Message, StringComparison.Ordinal);
    }

    private static class Text
    {
        internal static string FirstRuleLine(string rule)
        {
            foreach (var line in rule.Split('\n'))
            {
                if (line.StartsWith("ACTION", StringComparison.Ordinal))
                {
                    return line;
                }
            }

            return string.Empty;
        }
    }
}