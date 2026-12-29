using System.Security.Cryptography;

namespace UotanStudio.Pipeline.Delivery;

/// <summary>
/// Supplies private keys to delivery builders without coupling the delivery library to key storage. Hosts and
/// headless callers implement this interface and inject it through <see cref="DeliveryService"/>; signed output
/// fails honestly when no provider is available.
/// <para>向交付构建器提供私钥，使交付库不依赖具体的密钥存储实现。宿主或无头调用方实现本接口并经
/// <see cref="DeliveryService"/> 注入；缺少供应器时签名输出按 <see cref="DeliverySigning.Load"/> 如实失败。</para>
/// </summary>
public interface IDeliverySigningKeyProvider
{
    /// <summary>Loads and returns the RSA private key for a path. <para>按路径加载并返回 RSA 私钥。</para></summary>
    /// <param name="path">
    /// Key path recorded in the delivery plan; the implementation decides how to resolve it into key material.
    /// <para>计划中记录的密钥路径，由实现决定如何解析为实际密钥材料。</para>
    /// </param>
    /// <returns>An RSA private key instance the caller disposes.
    /// <para>调用方负责释放的 RSA 私钥实例。</para></returns>
    RSA LoadPrivateKey(string path);
}

internal static class DeliverySigning
{
    /// <summary>
    /// Loads the RSA private key for a path; throws InvalidOperationException when no provider is configured, indicating signed output needs a key provider.
    /// <para>从路径加载 RSA 私钥；未配置 provider 时抛出 InvalidOperationException，表明签名输出需要密钥供应器。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="provider"/> is <see langword="null"/>,
    /// so signed output cannot be produced.
    /// <para><paramref name="provider"/> 为 <see langword="null"/>，无法产出签名输出。</para></exception>
    internal static RSA Load(IDeliverySigningKeyProvider? provider, string path)
        => provider?.LoadPrivateKey(path)
            ?? throw new InvalidOperationException("A delivery signing-key provider is required for signed output.");
}