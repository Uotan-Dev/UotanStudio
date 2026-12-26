using System.Globalization;
using System.Text.Json;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Builds Nokia Care Suite JSON-RPC 2.0 requests and parses their JSON responses without reflection or
/// runtime serialization metadata.
/// <para>在不使用反射或运行期序列化元数据的前提下构建 Nokia Care Suite JSON-RPC 2.0 请求并解析其 JSON 响应。</para>
/// </summary>
internal static class NokiaCareSuiteProtocol
{
    /// <summary>Builds one ASCII JSON-RPC request with no trailing newline.
    /// <para>构建一条无换行结尾的 ASCII JSON-RPC 请求。</para>
    /// </summary>
    /// <param name="id">Message id starting at 0 and increasing per session. <para>消息 ID，从 0 开始并在每个会话内递增。</para></param>
    /// <param name="method">Exact method name. <para>精确的方法名。</para></param>
    /// <param name="subscriptionId">Optional <c>SubscriptionId</c> parameter placed before <c>MessageVersion</c>.
    /// <para>可选的 <c>SubscriptionId</c> 参数，置于 <c>MessageVersion</c> 之前。</para></param>
    /// <returns>The UTF-8 bytes of the JSON request, which are ASCII because the writer escapes non-ASCII text.
    /// <para>JSON 请求的 UTF-8 字节；由于写入器会转义非 ASCII 文本，实际为 ASCII。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="method"/> is <see langword="null"/>.
    /// <para><paramref name="method"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="method"/> is empty or whitespace.
    /// <para><paramref name="method"/> 为空或空白。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is negative.
    /// <para><paramref name="id"/> 为负数。</para></exception>
    internal static byte[] BuildRequest(int id, string method, int? subscriptionId = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", WindowsPhoneConstants.JsonRpcVersion);
            writer.WriteNumber("id", id);
            writer.WriteString("method", method);
            writer.WriteStartObject("params");
            if (subscriptionId is int subscription)
            {
                writer.WriteNumber(WindowsPhoneConstants.SubscriptionIdProperty, subscription);
            }

            writer.WriteNumber(WindowsPhoneConstants.MessageVersionProperty, WindowsPhoneConstants.MessageVersion);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>Parses a complete JSON-RPC response into its <c>result</c> object.
    /// <para>把完整的 JSON-RPC 响应解析为其 <c>result</c> 对象。</para>
    /// </summary>
    /// <param name="payload">Response bytes, optionally followed by NUL padding. <para>响应字节，末尾可选带 NUL 填充。</para></param>
    /// <param name="expectedId">Current request id. <para>当前请求编号。</para></param>
    /// <param name="requireId">Require a correlated reply after an uncertain write. <para>写入结果不明确时必须核对回复编号。</para></param>
    /// <returns>Null for an unrelated reply, otherwise the parsed response.
    /// <para>不相关的回复返回空值，否则返回已解析的响应。</para></returns>
    /// <exception cref="NokiaCareSuiteProtocolException">The bytes are not valid JSON, the root is not an object,
    /// an <c>error</c> member is present, or no object <c>result</c> member exists.
    /// <para>字节不是合法 JSON、根不是对象、存在 <c>error</c> 成员，或没有对象类型的 <c>result</c> 成员。</para></exception>
    internal static NokiaCareSuiteResponse? ParseResponse(ReadOnlyMemory<byte> payload, int expectedId, bool requireId)
    {
        var length = TrimTrailingPadding(payload.Span);
        if (length == 0)
        {
            throw new NokiaCareSuiteProtocolException("The Nokia Care Suite response is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payload[..length], new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException exception)
        {
            throw new NokiaCareSuiteProtocolException(
                "The Nokia Care Suite response is not valid JSON: " + exception.Message, exception);
        }

        try
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new NokiaCareSuiteProtocolException("The Nokia Care Suite response root is not an object.");
            }

            if (root.TryGetProperty("id", out var id)
                ? id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var value) || value != expectedId
                : requireId)
            {
                document.Dispose();
                return null;
            }

            if (root.TryGetProperty("error", out var error))
            {
                throw new NokiaCareSuiteProtocolException(
                    "The Nokia Care Suite endpoint returned an error: " + DescribeError(error));
            }

            if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
            {
                throw new NokiaCareSuiteProtocolException(
                    "The Nokia Care Suite response does not contain a result object.");
            }

            return new NokiaCareSuiteResponse(document, result);
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reports whether a response prefix is valid JSON that still lacks its closing tokens, so a bulk IN read can
    /// continue; malformed input and complete JSON both answer <see langword="false"/>.
    /// <para>报告响应前缀是否为仍缺少结束标记的合法 JSON，使批量 IN 读取可以继续；畸形输入与完整 JSON 都返回
    /// <see langword="false"/>。</para>
    /// </summary>
    /// <param name="payload">Bytes collected so far. <para>目前收集到的字节。</para></param>
    /// <returns><see langword="true"/> when more bytes are required to complete the JSON value.
    /// <para>还需要更多字节才能完成 JSON 值时返回 <see langword="true"/>。</para></returns>
    internal static bool IsIncompleteResponse(ReadOnlyMemory<byte> payload)
    {
        var length = TrimTrailingPadding(payload.Span);
        if (length == 0)
        {
            return true;
        }

        var reader = new Utf8JsonReader(payload.Span[..length], isFinalBlock: false, state: default);
        var lastToken = JsonTokenType.None;
        try
        {
            while (reader.Read())
            {
                lastToken = reader.TokenType;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        if (reader.BytesConsumed < length)
        {
            return true;
        }

        return lastToken switch
        {
            JsonTokenType.EndObject or JsonTokenType.EndArray or JsonTokenType.String or JsonTokenType.Number
                or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null => reader.CurrentDepth != 0,
            _ => true,
        };
    }

    private static int TrimTrailingPadding(ReadOnlySpan<byte> payload)
    {
        var end = payload.Length;
        while (end > 0 && IsPadding(payload[end - 1]))
        {
            end--;
        }

        return end;
    }

    private static bool IsPadding(byte value) => value is 0x00 or 0x09 or 0x0A or 0x0D or 0x20;

    private static string DescribeError(JsonElement error)
    {
        if (error.ValueKind == JsonValueKind.Object)
        {
            string? code = error.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var codeValue)
                ? codeValue.ToString(CultureInfo.InvariantCulture)
                : null;
            var message = error.TryGetProperty("message", out var messageElement)
                && messageElement.ValueKind == JsonValueKind.String
                    ? messageElement.GetString()
                    : null;
            if (!string.IsNullOrEmpty(message))
            {
                if (message.Length > WindowsPhoneConstants.MaximumErrorTextLength)
                {
                    message = message[..WindowsPhoneConstants.MaximumErrorTextLength];
                }

                return code is null ? "'" + message + "'" : "code " + code + ": '" + message + "'";
            }

            if (code is not null)
            {
                return "code " + code;
            }
        }

        return "an unspecified error";
    }
}

/// <summary>
/// One parsed Nokia Care Suite response whose <c>result</c> members are read with strict JSON value kinds.
/// <para>一条已解析的 Nokia Care Suite 响应，其 <c>result</c> 成员按严格 JSON 值类型读取。</para>
/// </summary>
internal sealed class NokiaCareSuiteResponse : IDisposable
{
    private readonly JsonDocument _document;
    private readonly JsonElement _result;

    /// <summary>Wraps the document and its <c>result</c> object. <para>包装文档及其 <c>result</c> 对象。</para></summary>
    /// <param name="document">Owning document disposed with this response. <para>随本响应释放的所属文档。</para></param>
    /// <param name="result">The object-valued <c>result</c> element. <para>对象类型的 <c>result</c> 元素。</para></param>
    internal NokiaCareSuiteResponse(JsonDocument document, JsonElement result)
    {
        _document = document;
        _result = result;
    }

    /// <summary>Reads one string property. <para>读取一个字符串属性。</para></summary>
    /// <param name="propertyName">Exact result member name. <para>精确的结果成员名。</para></param>
    /// <param name="value">The string, or empty when the member is absent or not a string.
    /// <para>字符串；成员缺失或不是字符串时为空。</para></param>
    /// <returns><see langword="true"/> when a string member was present. <para>存在字符串成员时为 <see langword="true"/>。</para></returns>
    internal bool TryGetString(string propertyName, out string value)
    {
        if (_result.TryGetProperty(propertyName, out var element) && element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString() ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Reads one boolean property, accepting JSON booleans and case-insensitive <c>"true"</c>/<c>"false"</c>
    /// strings. <para>读取一个布尔属性，接受 JSON 布尔值以及大小写不敏感的 <c>"true"</c>/<c>"false"</c> 字符串。</para>
    /// </summary>
    /// <param name="propertyName">Exact result member name. <para>精确的结果成员名。</para></param>
    /// <param name="value">The boolean, or <see langword="false"/> when unreadable.
    /// <para>布尔值；不可读时为 <see langword="false"/>。</para></param>
    /// <returns><see langword="true"/> when the member carried a boolean representation.
    /// <para>成员携带布尔表示时为 <see langword="true"/>。</para></returns>
    internal bool TryGetBoolean(string propertyName, out bool value)
    {
        if (_result.TryGetProperty(propertyName, out var element))
        {
            if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                value = element.GetBoolean();
                return true;
            }

            if (element.ValueKind == JsonValueKind.String
                && bool.TryParse(element.GetString()?.Trim(), out value))
            {
                return true;
            }
        }

        value = false;
        return false;
    }

    /// <summary>Reads one byte-array property encoded as a JSON array of 0 through 255 integers.
    /// <para>读取以 0 至 255 整数 JSON 数组编码的字节数组属性。</para></summary>
    /// <param name="propertyName">Exact result member name. <para>精确的结果成员名。</para></param>
    /// <param name="value">The bytes, or an empty array when unreadable or over the length bound.
    /// <para>字节数组；不可读或超过长度上限时为空数组。</para></param>
    /// <returns><see langword="true"/> when the member was a valid byte array.
    /// <para>成员是合法字节数组时为 <see langword="true"/>。</para></returns>
    internal bool TryGetBytes(string propertyName, out byte[] value)
    {
        if (_result.TryGetProperty(propertyName, out var element)
            && element.ValueKind == JsonValueKind.Array
            && element.GetArrayLength() <= WindowsPhoneConstants.MaximumByteArrayLength)
        {
            var bytes = new byte[element.GetArrayLength()];
            var index = 0;
            var valid = true;
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetByte(out var number))
                {
                    valid = false;
                    break;
                }

                bytes[index++] = number;
            }

            if (valid)
            {
                value = bytes;
                return true;
            }
        }

        value = [];
        return false;
    }

    /// <inheritdoc/>
    public void Dispose() => _document.Dispose();
}

/// <summary>
/// Failure of one Nokia Care Suite exchange: malformed JSON, a JSON-RPC error member, or a missing result object.
/// <para>一次 Nokia Care Suite 交互的失败：JSON 畸形、出现 JSON-RPC error 成员，或缺少 result 对象。</para>
/// </summary>
internal sealed class NokiaCareSuiteProtocolException : Exception
{
    /// <summary>Initializes the exception with a diagnostic message.
    /// <para>使用诊断消息初始化异常。</para></summary>
    /// <param name="message">English diagnostic text. <para>英文诊断文本。</para></param>
    internal NokiaCareSuiteProtocolException(string message) : base(message)
    {
    }

    /// <summary>Initializes the exception with a diagnostic message and inner cause.
    /// <para>使用诊断消息与内部原因初始化异常。</para></summary>
    /// <param name="message">English diagnostic text. <para>英文诊断文本。</para></param>
    /// <param name="innerException">The underlying JSON failure. <para>底层 JSON 失败。</para></param>
    internal NokiaCareSuiteProtocolException(string message, Exception innerException) : base(message, innerException)
    {
    }
}