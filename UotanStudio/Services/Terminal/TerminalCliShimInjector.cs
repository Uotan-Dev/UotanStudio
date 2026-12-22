using System.Text;

using UotanStudio.Core.IO;

namespace UotanStudio.Services.Terminal;

/// <summary>
/// Prepares lightweight, zero-extra-binary shell shims under <see cref="AppPaths.TerminalShims"/>
/// and produces the merged environment variables and shell arguments so integrated terminals route
/// <c>adb</c>, <c>fastboot</c>, and <c>hdc</c> to <see cref="TerminalCliBridgeServer"/>.
/// <para>在 <see cref="AppPaths.TerminalShims"/> 下准备免额外二进制的轻量 Shell 垫片，并生成合并后的环境变量
/// 与启动参数，使集成终端把 <c>adb</c>、<c>fastboot</c> 与 <c>hdc</c> 路由至
/// <see cref="TerminalCliBridgeServer"/>。</para>
/// </summary>
internal static class TerminalCliShimInjector
{
    private static readonly string[] InterceptedTools = ["adb", "fastboot", "hdc"];
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private const string PowerShellBridgeScriptName = "uotan-cli-bridge.ps1";
    private const string PowerShellInitScriptName = "uotan-profile-init.ps1";

    internal sealed record SpawnInjection(
        string[] Arguments,
        Dictionary<string, string> Environment);

    internal static SpawnInjection PrepareForSpawn(
        TerminalProfile profile,
        string pipeName,
        string token,
        string? shimDirectory = null,
        string? hostExecutablePath = null,
        bool? isWindowsOverride = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        var directory = shimDirectory ?? AppPaths.TerminalShims;
        var hostExe = hostExecutablePath ?? Environment.ProcessPath ?? string.Empty;

        var env = new Dictionary<string, string>(
            isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        {
            ["TERM"] = "xterm-256color",
            ["COLORTERM"] = "truecolor",
            ["TERM_PROGRAM"] = "UotanStudio",
            [TerminalCliBridgeProtocol.PipeEnvVar] = pipeName,
            [TerminalCliBridgeProtocol.TokenEnvVar] = token,
        };

        if (!string.IsNullOrWhiteSpace(hostExe))
        {
            env[TerminalCliBridgeProtocol.HostExeEnvVar] = hostExe;
        }

        var arguments = profile.Arguments;
        try
        {
            Directory.CreateDirectory(directory);
            if (isWindows)
            {
                var psBridgePath = Path.Combine(directory, PowerShellBridgeScriptName);
                var psInitPath = Path.Combine(directory, PowerShellInitScriptName);
                WriteIfChanged(psBridgePath, BuildPowerShellBridgeScript());
                WriteIfChanged(psInitPath, BuildPowerShellInitScript());
                env[TerminalCliBridgeProtocol.PsBridgeScriptEnvVar] = psBridgePath;

                foreach (var tool in InterceptedTools)
                {
                    var cmdPath = Path.Combine(directory, tool + ".cmd");
                    WriteIfChanged(cmdPath, BuildWindowsCmdShim(tool));
                }

                if (IsPowerShellExecutable(profile.Executable))
                {
                    arguments = AppendPowerShellInit(profile.Arguments, psInitPath);
                }
            }
            else
            {
                foreach (var tool in InterceptedTools)
                {
                    var scriptPath = Path.Combine(directory, tool);
                    WriteIfChanged(scriptPath, BuildUnixShellShim(tool));
                    SetUnixExecutableMode(scriptPath);
                }
            }

            var existingPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            var separator = isWindows ? ';' : ':';
            env["PATH"] = string.IsNullOrEmpty(existingPath)
                ? directory
                : directory + separator + existingPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            LogService.Instance.Write(LogLevel.Warn, "TerminalBridge",
                $"Failed to prepare terminal CLI shims in '{directory}': {ex.Message}");
        }

        return new SpawnInjection(arguments, env);
    }

    internal static bool IsPowerShellExecutable(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var fileName = Path.GetFileName(executablePath);
        return string.Equals(fileName, "pwsh.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "powershell.exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "pwsh", StringComparison.OrdinalIgnoreCase);
    }

    private static string[] AppendPowerShellInit(string[] originalArguments, string initScriptPath)
    {
        var escaped = initScriptPath.Replace("'", "''", StringComparison.Ordinal);
        return [.. originalArguments, "-NoExit", "-Command", $". '{escaped}'"];
    }

    private static string BuildWindowsCmdShim(string tool)
        => $"@echo off\r\npowershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"%UOTAN_CLI_PS1%\" {tool} %*\r\n";

    private static string BuildUnixShellShim(string tool)
        => $"#!/bin/sh\nexec \"${TerminalCliBridgeProtocol.HostExeEnvVar}\" {TerminalCliBridgeProtocol.BridgeFlag} {tool} \"$@\"\n";

    private static string BuildPowerShellInitScript()
        => """
           function global:adb { & $env:UOTAN_CLI_PS1 'adb' @args }
           function global:fastboot { & $env:UOTAN_CLI_PS1 'fastboot' @args }
           function global:hdc { & $env:UOTAN_CLI_PS1 'hdc' @args }
           """.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    private static string BuildPowerShellBridgeScript()
        => """
           if ($args.Length -lt 1) {
               [Console]::Error.WriteLine("UotanStudio terminal bridge requires a tool name.")
               $global:LASTEXITCODE = 1
               exit 1
           }

           $Tool = [string]$args[0]
           $ToolArgs = if ($args.Length -gt 1) { @($args[1..($args.Length - 1)]) } else { @() }

           $pipeName = $env:UOTAN_CLI_PIPE
           $token = $env:UOTAN_CLI_TOKEN
           if ([string]::IsNullOrWhiteSpace($pipeName) -or [string]::IsNullOrWhiteSpace($token)) {
               [Console]::Error.WriteLine("$Tool`: UotanStudio terminal bridge is not configured in this shell.")
               $global:LASTEXITCODE = 1
               exit 1
           }

           function Write-Int32LE([System.IO.Stream]$s, [int]$v) {
               $b = [System.BitConverter]::GetBytes([int]$v)
               $s.Write($b, 0, 4)
           }

           function Write-Utf8String([System.IO.Stream]$s, [string]$text) {
               $bytes = [System.Text.Encoding]::UTF8.GetBytes($text)
               Write-Int32LE $s $bytes.Length
               if ($bytes.Length -gt 0) {
                   $s.Write($bytes, 0, $bytes.Length)
               }
           }

           function Read-ExactBytes([System.IO.Stream]$s, [int]$count) {
               $buf = [byte[]]::new($count)
               $offset = 0
               while ($offset -lt $count) {
                   $n = $s.Read($buf, $offset, $count - $offset)
                   if ($n -le 0) {
                       return $null
                   }
                   $offset += $n
               }
               return ,$buf
           }

           $pipe = $null
           $exitCode = 1
           $pendingOut = ''
           try {
               $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [System.IO.Pipes.PipeDirection]::InOut)
               $pipe.Connect(3000)

               $cwd = (Get-Location).ProviderPath
               Write-Int32LE $pipe 1
               Write-Utf8String $pipe $token
               Write-Utf8String $pipe $Tool
               Write-Utf8String $pipe $cwd
               Write-Int32LE $pipe $ToolArgs.Count
               foreach ($a in $ToolArgs) {
                   Write-Utf8String $pipe ([string]$a)
               }
               $pipe.Flush()

               while ($true) {
                   $header = Read-ExactBytes $pipe 5
                   if ($null -eq $header) {
                       break
                   }

                   $frameType = $header[0]
                   $len = [System.BitConverter]::ToInt32($header, 1)
                   if ($len -lt 0 -or $len -gt 1048576) {
                       break
                   }

                   $payload = if ($len -gt 0) { Read-ExactBytes $pipe $len } else { [byte[]]::new(0) }
                   if ($len -gt 0 -and $null -eq $payload) {
                       break
                   }

                   if ($frameType -eq 1) {
                       $pendingOut += [System.Text.Encoding]::UTF8.GetString($payload)
                       while ($true) {
                           $nl = $pendingOut.IndexOf([char]10)
                           if ($nl -lt 0) {
                               break
                           }

                           $line = $pendingOut.Substring(0, $nl)
                           if ($line.EndsWith([char]13)) {
                               $line = $line.Substring(0, $line.Length - 1)
                           }

                           Write-Output $line
                           $pendingOut = $pendingOut.Substring($nl + 1)
                       }
                   }
                   elseif ($frameType -eq 2) {
                       $errText = [System.Text.Encoding]::UTF8.GetString($payload)
                       [Console]::Error.Write($errText)
                   }
                   elseif ($frameType -eq 3) {
                       if ($len -ge 4) {
                           $exitCode = [System.BitConverter]::ToInt32($payload, 0)
                       }
                       else {
                           $exitCode = 0
                       }
                       break
                   }
               }

               if ($pendingOut.Length -gt 0) {
                   if ($pendingOut.EndsWith([char]13)) {
                       $pendingOut = $pendingOut.Substring(0, $pendingOut.Length - 1)
                   }
                   Write-Output $pendingOut
               }
           }
           catch {
               [Console]::Error.WriteLine("$Tool`: UotanStudio bridge error: $($_.Exception.Message)")
               $exitCode = 1
           }
           finally {
               if ($null -ne $pipe) {
                   $pipe.Dispose()
               }
           }

           $global:LASTEXITCODE = $exitCode
           if ($MyInvocation.InvocationName -ne '&') {
               exit $exitCode
           }
           """.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    private static void WriteIfChanged(string path, string content)
    {
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path, Utf8NoBom);
            if (string.Equals(existing, content, StringComparison.Ordinal))
            {
                return;
            }
        }

        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tempPath, content, Utf8NoBom);
            AtomicPublish.Publish(tempPath, path);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static void SetUnixExecutableMode(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

#pragma warning disable CA1416
        File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
#pragma warning restore CA1416
    }
}