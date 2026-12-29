using System.Text;

namespace UotanStudio.Comm.Protocols.Hdc;

internal static class HdcServerRemoteCommand
{
    private const string RemoteMarker = "remote";

    /// <summary>
    /// Builds one remote-client command line with the <c>remote -cwd</c> marker and supplied host directory
    /// placed between the command words and the arguments, as the vendor client does.
    /// <para>构建一条 remote-client 命令行：把 <c>remote -cwd</c> 标记与给定宿主目录放在命令词之后、参数之前，
    /// 与 vendor 客户端一致。</para>
    /// </summary>
    /// <param name="command">Command words such as <c>file send</c>. <para>命令词，例如 <c>file send</c>。</para></param>
    /// <param name="hostDirectory">Host directory broadcast as the <c>-cwd</c> option; callers pass the directory of
    /// the local file involved so the command never depends on the process working directory. <see langword="null"/>
    /// or blank falls back to the process working directory.
    /// <para>作为 <c>-cwd</c> 选项广播的宿主目录；调用方传入本次本地文件所在目录，使命令不依赖进程工作目录。
    /// 为 <see langword="null"/> 或空白时回退到进程工作目录。</para></param>
    /// <param name="arguments">Path or option arguments appended in order; empty strings are skipped.
    /// <para>在标记之后按顺序追加的路径或选项参数；空串会被跳过。</para></param>
    /// <returns>The complete command text sent NUL-terminated to the host server.
    /// <para>以 NUL 结尾发送到宿主 server 的完整命令文本。</para></returns>
    /// <exception cref="ArgumentException">An argument contains a quote or NUL character.
    /// <para>某个参数包含引号或 NUL 字符。</para></exception>
    internal static string Build(string command, string? hostDirectory, params ReadOnlySpan<string> arguments)
    {
        var builder = new StringBuilder(command);
        builder.Append(' ').Append(RemoteMarker).Append(" -cwd ").Append('"').Append(HostDirectory(hostDirectory)).Append('"');
        foreach (var argument in arguments)
        {
            if (argument.Length == 0) continue;
            builder.Append(' ').Append(Quote(argument));
        }

        return builder.ToString();
    }

    /// <summary>
    /// Quotes one command argument the way the remote client expects, only when it contains whitespace.
    /// <para>按 remote 客户端约定的方式引用单个命令参数，仅在包含空白时加引号。</para>
    /// </summary>
    /// <param name="value">Argument text that must not contain a quote or NUL character.
    /// <para>参数文本；不得包含引号或 NUL 字符。</para></param>
    /// <returns>The argument, quoted when it contains whitespace. <para>包含空白时加引号的参数。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is blank, or contains a quote or NUL character.
    /// <para><paramref name="value"/> 为空，或包含引号或 NUL 字符。</para></exception>
    internal static string Quote(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Contains('"') || value.Contains('\0'))
            throw new ArgumentException("HDC remote commands cannot carry quotes or NUL characters.", nameof(value));
        return value.Any(char.IsWhiteSpace) ? "\"" + value + "\"" : value;
    }

    private static string HostDirectory(string? requested)
    {
        var directory = string.IsNullOrWhiteSpace(requested) ? Environment.CurrentDirectory : requested;
        if (directory.Length == 0 || directory.Contains('"') || directory.Contains('\0'))
        {
            directory = UotanStudio.Paths.PathRoots.TempRoot;
        }

        return directory.EndsWith(Path.DirectorySeparatorChar) ? directory : directory + Path.DirectorySeparatorChar;
    }
}