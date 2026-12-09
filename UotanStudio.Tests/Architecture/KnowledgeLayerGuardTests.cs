using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Freezes the knowledge layer as a leaf: <c>UotanStudio.Comm/Knowledge</c> carries vendor, port and stage facts
/// that classifiers, the protocol tree and the device layer all read, so it may never import a protocol, a device
/// or a transport namespace. Data that lives here is the single source of the fact; a consumer delegates to it
/// instead of restating it.
/// <para>冻结知识层为叶子：<c>UotanStudio.Comm/Knowledge</c> 承载厂商、端口与阶段事实，分类器、协议树与设备层都会
/// 读取它，因此它绝不能导入协议、设备或传输命名空间。此处承载的数据即是该事实的唯一来源；消费方委托给它，而不是
/// 重述一份。</para>
/// </summary>
public class KnowledgeLayerGuardTests
{
    private const string KnowledgeDirectory = "UotanStudio.Comm/Knowledge";

    /// <summary>
    /// Namespace roots the knowledge layer may never import. Each one sits above the knowledge layer in the
    /// dependency direction, so an import of any of them would invert the graph the README's Layers table declares.
    /// <para>知识层绝不可导入的命名空间根。每一个在依赖方向上都位于知识层之上，因此导入其中任何一个都会反转
    /// README 的 Layers 表所声明的依赖图。</para>
    /// </summary>
    private static readonly string[] ForbiddenRoots =
    [
        "UotanStudio.Comm.Protocols",
        "UotanStudio.Comm.Devices",
        "UotanStudio.Comm.Transports",
        "UotanStudio.Comm.Routing",
    ];

    /// <summary>
    /// The knowledge layer must exist, because it is where port knowledge lives rather than in a protocol folder.
    /// <para>知识层必须存在，因为端口知识归它承载，而不是留在某个协议目录里。</para>
    /// </summary>
    [Fact]
    public void KnowledgeLayer_Exists()
    {
        var root = RepositoryLayout.LocateRoot();
        var directory = Path.Combine(root, KnowledgeDirectory.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(directory), $"The knowledge layer is missing at '{KnowledgeDirectory}'.");
        Assert.True(Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories).Length > 0,
            $"{KnowledgeDirectory} must carry source files.");
    }

    /// <summary>
    /// No knowledge-layer file may import a protocol, device, transport or routing namespace, which is what keeps
    /// the layer a leaf and lets the protocol tree consume it without a cycle.
    /// <para>任何知识层文件都不得导入协议、设备、传输或路由命名空间，这正是该层保持为叶子、并让协议树可以消费它而
    /// 不形成循环的原因。</para>
    /// </summary>
    [Fact]
    public void KnowledgeLayer_ImportsNoUpperLayer()
    {
        var offenders = new List<string>();
        foreach (var (relativePath, content) in RepositoryLayout.SourceFiles(KnowledgeDirectory))
        {
            foreach (var root in RepositoryLayout.ForbiddenImports(content, ForbiddenRoots))
            {
                offenders.Add($"{relativePath}: imports {root}");
            }
        }

        Assert.True(offenders.Count == 0,
            "The knowledge layer is a leaf and may not import a protocol, device, transport or routing namespace:\n"
            + string.Join("\n", offenders));
    }

    /// <summary>
    /// Every knowledge-layer file must declare a namespace beneath the knowledge root, so a reader can tell
    /// knowledge from implementation by the namespace alone.
    /// <para>每个知识层文件都必须声明位于知识根之下的命名空间，使读者仅凭命名空间就能区分知识与实现。</para>
    /// </summary>
    [Fact]
    public void KnowledgeLayer_DeclaresNamespacesBeneathTheKnowledgeRoot()
    {
        const string expected = "UotanStudio.Comm.Knowledge";
        var offenders = new List<string>();
        foreach (var (relativePath, content) in RepositoryLayout.SourceFiles(KnowledgeDirectory))
        {
            foreach (var name in RepositoryLayout.Namespaces(content))
            {
                if (!string.Equals(name, expected, StringComparison.Ordinal)
                    && !name.StartsWith(expected + ".", StringComparison.Ordinal))
                {
                    offenders.Add($"{relativePath}: declares {name}, expected {expected}.*");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Knowledge-layer files must declare a namespace beneath " + expected + ":\n"
            + string.Join("\n", offenders));
    }

    /// <summary>
    /// Protocol folders carry implementation only, so a port-knowledge table may not reappear under
    /// <c>Protocols/</c>. This is the rule that moved the boot port table into the knowledge layer.
    /// <para>协议目录只承载实现，因此端口知识表不得重新出现在 <c>Protocols/</c> 下。正是这条规则把启动端口表移进了
    /// 知识层。</para>
    /// </summary>
    [Fact]
    public void Protocols_DoNotDeclareThePortTableNamespace()
    {
        var offenders = new List<string>();
        foreach (var (relativePath, content) in RepositoryLayout.SourceFiles("UotanStudio.Comm/Protocols"))
        {
            foreach (var name in RepositoryLayout.Namespaces(content))
            {
                if (name.StartsWith("UotanStudio.Comm.Protocols.BootPort", StringComparison.Ordinal))
                {
                    offenders.Add($"{relativePath}: declares {name}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Port knowledge belongs to UotanStudio.Comm.Knowledge.Ports, not to a Protocols/ folder:\n"
            + string.Join("\n", offenders));
    }
}