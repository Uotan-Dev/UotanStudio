using System.Text.Json;
using Acornima;
using Jint;
using Jint.Native;
using Jint.Runtime.Interop;

namespace UotanStudio.Scripting;

/// <summary>
/// Executes one untrusted script in a fresh, hardened JavaScript engine and returns a bounded JSON result.
/// <para>在全新的加固 JavaScript 引擎中执行一段不可信脚本，并返回有界 JSON 结果。</para>
/// </summary>
/// <remarks>
/// Scripts expose only one explicit host function over JSON strings. No CLR object is injected into JavaScript,
/// and every execution creates and disposes its own engine.
/// <para>脚本只通过 JSON 字符串使用一个显式宿主函数；不向 JavaScript 注入任何 CLR 对象，每次执行都会创建并释放独立引擎。</para>
/// </remarks>
public static class ScriptRunner
{
    private const string Bootstrap = """
        var uotan = Object.freeze({
            invoke: function (operation, args) {
                if (typeof operation !== "string") throw new TypeError("operation must be a string.");
                var payload = JSON.stringify(args === undefined ? {} : args);
                return JSON.parse(__host(operation, payload));
            },
            log: Object.freeze({
                info: function (message) { __host("log.write", JSON.stringify({ level: "info", message: String(message) })); },
                warn: function (message) { __host("log.write", JSON.stringify({ level: "warn", message: String(message) })); },
                error: function (message) { __host("log.write", JSON.stringify({ level: "error", message: String(message) })); }
            }),
            math: Object.freeze({
                clamp: function (value, minimum, maximum) {
                    if (!Number.isFinite(value) || !Number.isFinite(minimum) || !Number.isFinite(maximum) || minimum > maximum) {
                        throw new RangeError("clamp arguments must be finite and ordered.");
                    }
                    return Math.min(Math.max(value, minimum), maximum);
                },
                roundTo: function (value, digits) {
                    if (!Number.isFinite(value) || !Number.isInteger(digits) || digits < 0 || digits > 15) {
                        throw new RangeError("roundTo arguments are outside the accepted range.");
                    }
                    return Math.round(value * 10 ** digits) / 10 ** digits;
                }
            })
        });
        """;

    private const string MainInvocation = """
        (function () {
            if (typeof main !== "function") {
                throw new TypeError("Script must define a main(input) function.");
            }
            var input = JSON.parse(__inputJson);
            var result = main(input);
            if (result === undefined) return "null";
            var text = JSON.stringify(result);
            if (typeof text !== "string") {
                throw new TypeError("Script result is not JSON-serializable.");
            }
            return text;
        })()
        """;

    /// <summary>Runs one script from a bounded JSON input to a bounded JSON output.
    /// <para>把有界 JSON 输入执行到有界 JSON 输出。</para></summary>
    /// <param name="source">JavaScript text that defines <c>main(input)</c>.
    /// <para>定义 <c>main(input)</c> 的 JavaScript 文本。</para></param>
    /// <param name="inputJson">JSON text passed to <c>main</c>; defaults to an empty object.
    /// <para>传给 <c>main</c> 的 JSON 文本，默认是空对象。</para></param>
    /// <param name="host">Optional whitelist of host operations; null exposes only log operations.
    /// <para>可选的宿主操作白名单；为 null 时只暴露日志操作。</para></param>
    /// <param name="limits">Resource ceilings, or null for <see cref="ScriptLimits.Default"/>.
    /// <para>资源上限；为 null 时使用 <see cref="ScriptLimits.Default"/>。</para></param>
    /// <param name="cancellationToken">Cancels the whole operation.
    /// <para>取消整个操作。</para></param>
    /// <returns>The bounded structured success or failure result.
    /// <para>有界的结构化成功或失败结果。</para></returns>
    public static async Task<ScriptExecutionResult> RunAsync(
        string source,
        string inputJson = "{}",
        IScriptHost? host = null,
        ScriptLimits? limits = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputJson);
        var profile = limits ?? ScriptLimits.Default;
        var logs = new List<ScriptLogEntry>();
        if (!IsValidLimits(profile))
        {
            return ScriptExecutionResult.Failed("Script limits must be positive.", logs);
        }

        if (source.Length > profile.MaxSourceLength)
        {
            return ScriptExecutionResult.Failed($"Script source exceeds {profile.MaxSourceLength} characters.", logs);
        }
        if (inputJson.Length > profile.MaxInputLength)
        {
            return ScriptExecutionResult.Failed($"Script input exceeds {profile.MaxInputLength} characters.", logs);
        }
        if (!TryValidateJson(inputJson, profile, out var inputError))
        {
            return ScriptExecutionResult.Failed($"Script input is invalid: {inputError}", logs);
        }
        if (!TryCountNodes(source, profile.MaxNodeCount, out var nodeError))
        {
            return ScriptExecutionResult.Failed(nodeError, logs);
        }

        var allowed = host is null
            ? new HashSet<string>(StringComparer.Ordinal) { "log.write" }
            : new HashSet<string>(host.Operations, StringComparer.Ordinal) { "log.write" };
        var callCount = 0;
        try
        {
            var options = new Options { Strict = true };
            options.TimeoutInterval(profile.Timeout);
            options.MaxStatements(profile.MaxStatements);
            options.LimitMemory(profile.MaxMemoryBytes);
            options.CancellationToken(cancellationToken);
            options.Constraints.MaxRecursionDepth = profile.MaxRecursionDepth;
            options.Interop.Enabled = false;
            options.Interop.AllowGetType = false;
            options.Interop.AllowSystemReflection = false;
            options.Interop.AllowWrite = false;
            options.Host.StringCompilationAllowed = false;
            options.Debugger.Enabled = false;

            using var engine = new Engine(options);
            var hostFunction = new ClrFunction(engine, "__host",
                (_, arguments) => InvokeHost(arguments, host, allowed, logs, profile, ref callCount, cancellationToken));
            engine.SetValue("__host", hostFunction);
            engine.SetValue("__inputJson", inputJson);
            engine.Execute(Bootstrap);
            engine.Execute(source);
            var value = await engine.EvaluateAsync(MainInvocation, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!value.IsString())
            {
                return ScriptExecutionResult.Failed("Script main(input) must produce a JSON value.", logs);
            }
            var output = value.AsString();
            if (output.Length > profile.MaxResultLength)
            {
                return ScriptExecutionResult.Failed($"Script result exceeds {profile.MaxResultLength} characters.", logs);
            }
            if (!TryValidateJson(output, profile, out var outputError))
            {
                return ScriptExecutionResult.Failed($"Script result is not valid bounded JSON: {outputError}", logs);
            }
            return ScriptExecutionResult.Succeeded(output, [.. logs]);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return ScriptExecutionResult.Failed(DescribeError(exception), [.. logs]);
        }
    }

    private static JsValue InvokeHost(
        JsValue[] arguments,
        IScriptHost? host,
        HashSet<string> allowed,
        List<ScriptLogEntry> logs,
        ScriptLimits limits,
        ref int callCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++callCount > limits.MaxHostCalls)
        {
            throw new InvalidOperationException("Script exceeded the host call budget.");
        }
        if (arguments.Length != 2 || !arguments[0].IsString() || !arguments[1].IsString())
        {
            throw new InvalidOperationException("__host expects an operation string and a JSON string.");
        }
        var operation = arguments[0].AsString();
        var payload = arguments[1].AsString();
        if (operation.Length == 0 || operation.Length > 128 || payload.Length > limits.MaxInputLength)
        {
            throw new InvalidOperationException("Host operation arguments are outside the accepted bounds.");
        }
        if (!allowed.Contains(operation))
        {
            throw new InvalidOperationException($"Host operation '{operation}' is not available.");
        }
        if (!TryValidateJson(payload, limits, out var payloadError))
        {
            throw new ArgumentException($"Host operation arguments are invalid: {payloadError}");
        }

        string result;
        if (string.Equals(operation, "log.write", StringComparison.Ordinal))
        {
            result = WriteLog(payload, logs, limits);
        }
        else if (host is not null)
        {
            result = host.Invoke(operation, payload, cancellationToken);
            if (result.Length > limits.MaxResultLength)
            {
                throw new InvalidOperationException("Host operation result exceeds the result budget.");
            }
            if (!TryValidateJson(result, limits, out var resultError))
            {
                throw new InvalidOperationException($"Host operation returned invalid JSON: {resultError}");
            }
        }
        else
        {
            throw new InvalidOperationException("This host exposes no script operations.");
        }

        return JsString.Create(result);
    }

    private static string WriteLog(string payload, List<ScriptLogEntry> logs, ScriptLimits limits)
    {
        using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = limits.MaxJsonDepth });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("level", out var levelElement) || levelElement.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("message", out var messageElement) || messageElement.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException("log.write expects an object with string level and message fields.");
        }
        var level = levelElement.GetString() switch
        {
            "info" => ScriptLogLevel.Info,
            "warn" => ScriptLogLevel.Warn,
            "error" => ScriptLogLevel.Error,
            _ => throw new ArgumentException("log.write level must be info, warn or error.")
        };
        var message = messageElement.GetString()!;
        if (message.Length > limits.MaxLogMessageLength)
        {
            throw new ArgumentException($"Log message exceeds {limits.MaxLogMessageLength} characters.");
        }
        if (logs.Count < limits.MaxLogEntries)
        {
            logs.Add(new ScriptLogEntry(level, message));
        }
        return "null";
    }

    private static bool TryCountNodes(string source, int maximum, out string error)
    {
        var count = 0;
        try
        {
            void CountNode(Acornima.Ast.Node node, in Acornima.OnNodeContext context)
            {
                if (++count > maximum)
                {
                    throw new InvalidOperationException($"Script exceeds {maximum} abstract syntax tree nodes.");
                }
            }
            var options = new ParserOptions { OnNode = CountNode };
            new Parser(options).ParseScript(source);
            error = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            error = DescribeError(exception);
            return false;
        }
    }

    private static bool TryValidateJson(string json, ScriptLimits limits, out string error)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                MaxDepth = limits.MaxJsonDepth,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
            var pending = new Stack<JsonElement>();
            pending.Push(document.RootElement);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (current.ValueKind == JsonValueKind.Array)
                {
                    if (current.GetArrayLength() > limits.MaxJsonCollectionItems)
                    {
                        throw new InvalidOperationException("JSON array exceeds the collection item limit.");
                    }
                    foreach (var child in current.EnumerateArray())
                    {
                        pending.Push(child);
                    }
                }
                else if (current.ValueKind == JsonValueKind.Object)
                {
                    var count = 0;
                    foreach (var property in current.EnumerateObject())
                    {
                        if (++count > limits.MaxJsonCollectionItems)
                        {
                            throw new InvalidOperationException("JSON object exceeds the collection item limit.");
                        }
                        pending.Push(property.Value);
                    }
                }
            }
            error = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            error = exception.Message;
            return false;
        }
    }

    private static bool IsValidLimits(ScriptLimits limits) =>
        limits.Timeout > TimeSpan.Zero
        && limits.MaxStatements > 0
        && limits.MaxMemoryBytes > 0
        && limits.MaxRecursionDepth > 0
        && limits.MaxSourceLength > 0
        && limits.MaxInputLength > 0
        && limits.MaxResultLength > 0
        && limits.MaxNodeCount > 0
        && limits.MaxLogEntries > 0
        && limits.MaxLogMessageLength > 0
        && limits.MaxHostCalls > 0
        && limits.MaxJsonDepth > 0
        && limits.MaxJsonCollectionItems > 0;

    private static string DescribeError(Exception exception)
    {
        var text = string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType().Name : exception.Message;
        return text.Length <= 4_096 ? text : text[..4_096];
    }
}