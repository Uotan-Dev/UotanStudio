using System.Net;
using System.Text;
using UotanStudio.Assets;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Pins the production transport's logical address: the catalog and frame requests must use the
/// <c>github.com/{owner}/{repository}/raw/{ref}/...</c> shape every prefix-proxy mirror rewrites, and the transport
/// reports the host that actually served the bytes.
/// <para>固定生产传输的逻辑地址：目录与帧请求必须使用所有前缀代理镜像共用的
/// <c>github.com/{owner}/{repository}/raw/{ref}/...</c> 形状，并且传输实现报告实际提供字节的主机。</para>
/// </summary>
public sealed class HttpAssetSourceTransportTests
{
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("asset-bytes");

    [Fact]
    public async Task GetCatalogAsync_MirrorsDisabled_RequestsGitHubRawPath()
    {
        var token = TestContext.Current.CancellationToken;
        var handler = new RecordingHandler(Payload);
        using var client = new HttpClient(handler);
        var transport = new HttpAssetSourceTransport(client);
        var options = new AssetSourceOptions { EnableMirrors = false, Ref = "assets-2026.12.03-r1" };

        var bytes = await transport.GetCatalogAsync(options, token);

        Assert.Equal(Payload, bytes);
        Assert.Equal("github.com", transport.UsedHost);
        Assert.NotEmpty(handler.Requests);
        Assert.All(handler.Requests, request => Assert.Equal(
            "https://github.com/uotan-dev/uotanstudio.assets/raw/assets-2026.12.03-r1/index.json",
            request.AbsoluteUri));
    }

    [Fact]
    public async Task GetFrameAsync_MirrorsDisabled_RequestsGitHubRawPath()
    {
        var token = TestContext.Current.CancellationToken;
        var handler = new RecordingHandler(Payload);
        using var client = new HttpClient(handler);
        var transport = new HttpAssetSourceTransport(client);
        var options = new AssetSourceOptions { EnableMirrors = false };
        var entry = new AssetSourceEntry("delivery", "update-binary-arm64",
            "frames/delivery/update-binary-arm64.zst", AssetEncoding.Zstd, "source", Payload.LongLength,
            "9c120f0a849bc0aa5048daae2a3c0f6eecd828b5b33fce682a9622833f5feea6",
            "9c120f0a849bc0aa5048daae2a3c0f6eecd828b5b33fce682a9622833f5feea6");

        var bytes = await transport.GetFrameAsync(options, entry, token);

        Assert.Equal(Payload, bytes);
        Assert.Equal("github.com", transport.UsedHost);
        Assert.NotEmpty(handler.Requests);
        Assert.All(handler.Requests, request => Assert.Equal(
            "https://github.com/uotan-dev/uotanstudio.assets/raw/main/frames/delivery/update-binary-arm64.zst",
            request.AbsoluteUri));
    }

    private sealed class RecordingHandler(byte[] payload) : HttpMessageHandler
    {
        internal List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}