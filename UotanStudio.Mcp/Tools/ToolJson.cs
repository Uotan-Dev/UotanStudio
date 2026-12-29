using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol.Protocol;
using UotanStudio.Core;

namespace UotanStudio.Mcp.Tools;

internal static class ToolJson
{
    internal static JsonSerializerOptions SerializerOptions { get; } = CreateFrozenOptions();

    private static readonly JsonTypeInfo<ToolResult> ResultTypeInfo =
        (JsonTypeInfo<ToolResult>)SerializerOptions.GetTypeInfo(typeof(ToolResult));

    internal static JsonElement EmptyObjectSchema { get; } = JsonDocument.Parse("""{"type":"object","properties":{},"additionalProperties":false}""").RootElement.Clone();

    private static JsonSerializerOptions CreateFrozenOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = McpToolJsonContext.Default
        };
        options.MakeReadOnly();
        return options;
    }

    /// <summary>
    /// Serializes a result payload as the tool's JSON text output.
    /// <para>把结果负载序列化为工具的 JSON 文本输出。</para>
    /// </summary>
    /// <param name="result">
    /// Envelope written with camelCase names and without null properties; the optional
    /// <see cref="ToolResult.Data"/> is omitted when it is <see langword="null"/>.
    /// <para>以 camelCase 属性名写出并省略 null 属性的信封；可选的 <see cref="ToolResult.Data"/> 为 <see langword="null"/> 时不输出。</para>
    /// </param>
    public static string Serialize(ToolResult result) => JsonSerializer.Serialize(result, ResultTypeInfo);

    /// <summary>
    /// Converts a concrete payload into the envelope's JSON data without reflection.
    /// <para>不经反射把具体负载转换为信封的 JSON 数据。</para>
    /// </summary>
    /// <param name="value">Payload record registered in <see cref="McpToolJsonContext"/>.
    /// <para>已注册进 <see cref="McpToolJsonContext"/> 的负载记录。</para></param>
    /// <typeparam name="T">Concrete payload type; its metadata must exist in the source-generated context.
    /// <para>具体负载类型；其元数据必须存在于源生成上下文中。</para></typeparam>
    /// <returns>The payload as a detached JSON element. <para>作为独立 JSON 元素的负载。</para></returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has no generated metadata.
    /// <para><typeparamref name="T"/> 没有源生成元数据。</para></exception>
    public static JsonElement Data<T>(T value)
    {
        if (!SerializerOptions.TryGetTypeInfo(typeof(T), out JsonTypeInfo? info)
            || info is not JsonTypeInfo<T> typeInfo)
        {
            throw new InvalidOperationException(
                $"Type {typeof(T).Name} is not registered in {nameof(McpToolJsonContext)}.");
        }

        return JsonSerializer.SerializeToElement(value, typeInfo);
    }

    /// <summary>Gets source-generated type info for <typeparamref name="T"/>. <para>获取 <typeparamref name="T"/> 的源生成类型信息。</para></summary>
    internal static JsonTypeInfo<T> TypeInfo<T>()
    {
        if (!SerializerOptions.TryGetTypeInfo(typeof(T), out JsonTypeInfo? info) || info is not JsonTypeInfo<T> typeInfo)
        {
            throw new InvalidOperationException($"Type {typeof(T).Name} is not registered in {nameof(McpToolJsonContext)}.");
        }

        return typeInfo;
    }

    /// <summary>Serializes an arbitrary registered object as a JSON element. <para>将已注册对象序列化为 JSON 元素。</para></summary>
    internal static JsonElement DataObject(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!SerializerOptions.TryGetTypeInfo(value.GetType(), out JsonTypeInfo? info))
        {
            throw new InvalidOperationException($"Type {value.GetType().Name} is not registered in {nameof(McpToolJsonContext)}.");
        }

        return JsonSerializer.SerializeToElement(value, info);
    }
}

internal sealed record ToolResult(bool Success, string Summary, JsonElement? Data = null)
{
    /// <summary>Maps the envelope onto the protocol tool result. <para>把工具结果映射为协议结果。</para></summary>
    /// <returns>A protocol result carrying the text
    /// envelope, the error flag, and the structured data payload.
    /// <para>带文本信封、错误标志与结构化数据的协议结果。</para></returns>
    internal CallToolResult ToResult() => new()
    {
        Content = [new TextContentBlock { Text = ToolJson.Serialize(this) }],
        IsError = !Success,
        StructuredContent = Data
    };

    /// <summary>
    /// Preserves the exception type and message as a failure result; the SDK discards the message of any
    /// exception type other than <see cref="ModelContextProtocol.McpException"/>.
    /// <para>把异常的类型与消息保留为失败结果；SDK 会吞掉非 <see cref="ModelContextProtocol.McpException"/> 的消息。</para>
    /// </summary>
    /// <param name="exception">The exception raised while running the tool. <para>处理过程中抛出的异常。</para></param>
    /// <returns>A failure result whose summary is the type and message. <para>摘要为「类型: 消息」的失败结果。</para></returns>
    internal static ToolResult FromException(Exception exception) =>
        new(false, $"{exception.GetType().Name}: {exception.Message}");

    /// <summary>Maps a <see cref="FirmwareOpResult"/> into the envelope, preserving entries/metadata. <para>把 <see cref="FirmwareOpResult"/> 映射进信封，保留条目与元数据。</para></summary>
    /// <param name="op">
    /// Operation result whose success flag and summary become the envelope fields; entries,
    /// metadata and components are attached as structured data only when at least one of them
    /// is non-empty.
    /// <para>操作结果：其成功标志与摘要写入信封字段；只有条目、元数据、组件中至少一项非空时才附带结构化数据。</para>
    /// </param>
    public static ToolResult From(FirmwareOpResult op) => new(op.Success, op.Summary,
        op.Entries.Count == 0 && op.Metadata.Count == 0 && op.Components.Count == 0
            ? null
            : ToolJson.Data(new FirmwareData(op.Entries, op.Metadata, op.Components)));
}