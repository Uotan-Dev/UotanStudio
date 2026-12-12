using Avalonia.Controls;
using UotanStudio.Services.Ui;
using UotanStudio.UiAbstractions;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Root visual a single-view host installs as its <c>MainView</c>: it owns the layered composition, the presenter
/// and the in-process modal overlay, so no surface ever asks the platform for a second top level.
/// <para>单视图宿主安装为 <c>MainView</c> 的根视觉：它持有分层合成、呈现器与进程内模态叠加层，使任何表面都不会向平台
/// 请求第二个顶层。</para>
/// </summary>
/// <remarks>
/// Constructing the host installs its overlay through <see cref="ModalOverlayProvider"/>, so every dialog opened
/// afterwards composes in process instead of opening a window. Call <see cref="SetContent"/> once the shell content
/// exists; the working area stays empty until then, which renders as a blank root rather than failing.
/// <para>构造本宿主会经 <see cref="ModalOverlayProvider"/> 安装其叠加层，因此此后打开的每个对话框都在进程内合成，而不打开
/// 窗口。Shell 内容就绪后调用 <see cref="SetContent"/>；在此之前工作区为空，呈现为空白根而不是失败。</para>
/// </remarks>
public sealed class SingleViewShellHost : UserControl
{
    private readonly MdiLayerHost _layerHost;
    private readonly MdiShellPresenter _presenter;
    private readonly MdiModalOverlay _modalOverlay;

    /// <summary>
    /// Initializes the shell host and installs its modal overlay.
    /// <para>初始化 Shell 宿主并安装其模态叠加层。</para>
    /// </summary>
    public SingleViewShellHost()
    {
        _layerHost = new MdiLayerHost();
        Content = _layerHost;
        _presenter = new MdiShellPresenter(_layerHost);
        _modalOverlay = new MdiModalOverlay(_layerHost);
        ModalOverlayProvider.Install(_modalOverlay);
    }

    /// <summary>
    /// Gets the layered composition this host renders.
    /// <para>获取本宿主渲染的分层合成。</para>
    /// </summary>
    public MdiLayerHost LayerHost => _layerHost;

    /// <summary>
    /// Gets the presenter that turns surfaces into layers of this host.
    /// <para>获取把各表面转换成本宿主各层的呈现器。</para>
    /// </summary>
    public IShellPresenter ShellPresenter => _presenter;

    /// <summary>
    /// Gets the overlay dialogs are composed through.
    /// <para>获取对话框经其合成的叠加层。</para>
    /// </summary>
    public IModalOverlay ModalOverlay => _modalOverlay;

    /// <summary>
    /// Fills the working area with the shell content.
    /// <para>用 Shell 内容填充工作区。</para>
    /// </summary>
    /// <param name="content">The shell root, or <see langword="null"/> to clear it.
    /// <para>Shell 根内容；为 <see langword="null"/> 时清空。</para></param>
    public void SetContent(Control? content) => _layerHost.WorkingArea.Content = content;
}