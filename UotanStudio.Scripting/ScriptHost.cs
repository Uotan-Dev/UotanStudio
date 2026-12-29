namespace UotanStudio.Scripting;

/// <summary>
/// Whitelisted host operations callable from a script through the JSON bridge.
/// <para>脚本经 JSON 桥可调用的白名单宿主操作。</para>
/// </summary>
public interface IScriptHost
{
    /// <summary>Gets the exact operation names this host accepts.
    /// <para>获取此宿主接受的精确操作名。</para></summary>
    IReadOnlyCollection<string> Operations { get; }

    /// <summary>Invokes one whitelisted operation with bounded JSON arguments.
    /// <para>使用有界 JSON 参数调用一个白名单操作。</para></summary>
    /// <param name="operation">Operation name that is present in <see cref="Operations"/>.
    /// <para>存在于 <see cref="Operations"/> 的操作名。</para></param>
    /// <param name="argumentsJson">JSON object supplied by the script.
    /// <para>脚本提供的 JSON 对象。</para></param>
    /// <param name="cancellationToken">Cancels the host operation.
    /// <para>取消宿主操作。</para></param>
    /// <returns>JSON text returned to the script. <para>返回给脚本的 JSON 文本。</para></returns>
    string Invoke(string operation, string argumentsJson, CancellationToken cancellationToken);
}

/// <summary>
/// Host that accepts no script operations beyond the engine's built-in bounded log operation.
/// <para>除引擎内建的有界日志操作外不接受任何脚本操作的宿主。</para>
/// </summary>
public sealed class EmptyScriptHost : IScriptHost
{
    /// <summary>Gets the shared empty host instance.
    /// <para>获取共享的空宿主实例。</para></summary>
    public static EmptyScriptHost Instance { get; } = new();

    /// <inheritdoc/>
    public IReadOnlyCollection<string> Operations => [];

    /// <inheritdoc/>
    public string Invoke(string operation, string argumentsJson, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("This host exposes no script operations.");
}