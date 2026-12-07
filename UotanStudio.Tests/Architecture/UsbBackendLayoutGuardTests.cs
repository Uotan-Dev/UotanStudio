using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Freezes the shape of the native USB adapter layer: <c>Transports/Usb/Backend</c> carries the platform-neutral
/// base types at its root and one directory per operating system beneath it. Vendor-specific behaviour belongs to
/// the protocol tree, so a vendor directory appearing here means the layering has drifted and a protocol's wire
/// dialect is being expressed in the transport layer instead of in its own <c>Protocols/&lt;Vendor&gt;</c> home.
/// <para>冻结原生 USB 适配层的形态：<c>Transports/Usb/Backend</c> 根目录承载平台无关的基类型，其下每个目录
/// 对应一个操作系统。厂商专属行为属于协议树，因此此处出现厂商命名的目录就说明分层已经漂移，某个协议的线路
/// 方言被写进了传输层，而不是留在它自己的 <c>Protocols/&lt;Vendor&gt;</c> 归属里。</para>
/// </summary>
public class UsbBackendLayoutGuardTests
{
    private const string BackendDirectory = "UotanStudio.Comm/Transports/Usb/Backend";

    /// <summary>
    /// Operating-system adapters the backend layer may hold. A new platform is added here together with its
    /// adapter directory; a new vendor is not, because vendors are protocols rather than platforms.
    /// <para>后端层允许承载的操作系统适配器。新增平台时连同其适配器目录一起登记在此；新增厂商则不可以，
    /// 因为厂商是协议而不是平台。</para>
    /// </summary>
    private static readonly string[] OperatingSystemAdapters =
    [
        "Windows",
        "Linux",
        "MacOS",
        "Android",
        "Harmony",
    ];

    /// <summary>
    /// Every subdirectory of the backend layer must name an operating system, so platform-neutral code stays at
    /// the root and no protocol or vendor owns a folder in the transport layer.
    /// <para>后端层的每个子目录都必须以操作系统命名，使平台无关代码留在根目录，且没有任何协议或厂商在传输层
    /// 占有文件夹。</para>
    /// </summary>
    [Fact]
    public void BackendSubdirectories_AreOperatingSystemAdaptersOnly()
    {
        var root = RepositoryLayout.LocateRoot();
        var backend = Path.Combine(root, BackendDirectory.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(backend), $"The backend layer is missing at '{BackendDirectory}'.");

        var offenders = Directory.GetDirectories(backend)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Where(name => !OperatingSystemAdapters.Contains(name, StringComparer.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0,
            $"{BackendDirectory} holds operating-system adapters only; vendor behaviour belongs under Protocols/ "
            + "(see the Comm README's Layers table):\n" + string.Join("\n", offenders));
    }

    /// <summary>
    /// The root of the backend layer carries the shared base session type every adapter derives from, which is
    /// what keeps the per-OS directories from each re-implementing the transfer machinery.
    /// <para>后端层根目录承载每个适配器都派生的共享会话基类型，正是它使各操作系统目录不必各自重新实现传输
    /// 机制。</para>
    /// </summary>
    [Fact]
    public void BackendRoot_DeclaresTheSharedSessionBase()
    {
        var root = RepositoryLayout.LocateRoot();
        var backend = Path.Combine(root, BackendDirectory.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(backend), $"The backend layer is missing at '{BackendDirectory}'.");

        var declarations = Directory.GetFiles(backend, "*.cs")
            .Select(File.ReadAllText)
            .SelectMany(content => RepositoryLayout.Namespaces(content))
            .ToList();

        Assert.All(declarations, name =>
            Assert.Equal("UotanStudio.Comm.Transports.Usb.Backend", name));
    }

    /// <summary>
    /// Every operating-system adapter's namespace must sit under the backend root, so an adapter can import the
    /// shared base without the base ever importing one back.
    /// <para>每个操作系统适配器的命名空间都必须位于后端根之下，使适配器可以导入共享基类型，而基类型绝不会反向
    /// 导入某个适配器。</para>
    /// </summary>
    [Fact]
    public void OperatingSystemAdapters_DeclareNamespacesBeneathTheBackendRoot()
    {
        var root = RepositoryLayout.LocateRoot();
        var backend = Path.Combine(root, BackendDirectory.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(backend), $"The backend layer is missing at '{BackendDirectory}'.");

        var offenders = new List<string>();
        foreach (var adapter in OperatingSystemAdapters)
        {
            var directory = Path.Combine(backend, adapter);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var expected = $"UotanStudio.Comm.Transports.Usb.Backend.{adapter}";
            foreach (var file in Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                foreach (var name in RepositoryLayout.Namespaces(File.ReadAllText(file)))
                {
                    if (!string.Equals(name, expected, StringComparison.Ordinal)
                        && !name.StartsWith(expected + ".", StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}: declares {name}, expected {expected}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "An operating-system adapter must keep its namespace beneath the backend root:\n"
            + string.Join("\n", offenders));
    }
}