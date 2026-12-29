using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Sla;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    /// <summary>Resolves the shared directory key store, the DAA boot resource provider and the Boot ROM SLA provider from the pane's selected key directory and authentication file.
    /// The authentication file only overrides the DAA boot resources; Boot ROM SLA keys always come from the same directory store.
    /// <para>根据面板选定的密钥目录与认证文件解析共享的目录密钥库、DAA 启动资源提供方与 Boot ROM SLA 提供方。
    /// 认证文件只覆盖 DAA 启动资源；Boot ROM SLA 密钥始终来自同一个目录密钥库。</para></summary>
    /// <param name="keyDirectory">The selected keys directory, or null when none was selected.
    /// <para>选定的密钥目录；未选择时为 null。</para></param>
    /// <param name="authenticationFile">The selected explicit DAA authentication file, or null when none was selected.
    /// <para>选定的显式 DAA 认证文件；未选择时为 null。</para></param>
    /// <returns>The directory key store, the DAA boot resource provider and the Boot ROM SLA provider, each null when no applicable selection exists.
    /// <para>目录密钥库、DAA 启动资源提供方与 Boot ROM SLA 提供方；没有适用的选择时各自为 null。</para></returns>
    internal static (MtkDirectoryKeyStore? DirectoryStore, IMtkBootResourceProvider? BootResourceProvider, IMtkBromSlaProvider? BromSlaProvider)
        ResolveMtkStartupKeySources(string? keyDirectory, string? authenticationFile)
    {
        var directoryStore = string.IsNullOrWhiteSpace(keyDirectory) ? null : new MtkDirectoryKeyStore(keyDirectory);
        IMtkBootResourceProvider? bootResourceProvider = string.IsNullOrWhiteSpace(authenticationFile)
            ? directoryStore
            : new MtkFileBootResourceProvider(authenticationPath: authenticationFile);
        return (directoryStore, bootResourceProvider, directoryStore);
    }
}