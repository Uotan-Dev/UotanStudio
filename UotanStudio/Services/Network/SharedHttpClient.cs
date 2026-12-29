namespace UotanStudio.Services.Network;

internal static class SharedHttpClient
{
    private static readonly Lazy<HttpClient> _shared =
        new(static () => Create(TimeSpan.FromMinutes(5)));

    internal static HttpClient Shared => _shared.Value;

    /// <summary>
    /// Creates a dedicated client with the same user agent and the supplied timeout.
    /// <para>创建使用相同 User-Agent、采用给定超时的专用客户端。</para>
    /// </summary>
    /// <param name="timeout">Request timeout; must be positive or infinite. <para>请求超时；必须为正或无限。</para></param>
    /// <returns>A new client owned by the caller. <para>调用方持有的新客户端。</para></returns>
    internal static HttpClient Create(TimeSpan timeout) => new()
    {
        Timeout = timeout,
        DefaultRequestHeaders = { { "User-Agent", UotanStudio.Net.Http.HttpDownload.DefaultBrowserUserAgent } },
    };
}