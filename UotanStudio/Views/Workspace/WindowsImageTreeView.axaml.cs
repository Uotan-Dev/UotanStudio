using Avalonia.Controls;

namespace UotanStudio.Views.Workspace;

/// <summary>
/// Presents the Windows image directory tree inside the existing image workspace tool pane.
/// <para>在现有镜像工作区工具面板内呈现 Windows 镜像目录树。</para>
/// </summary>
public sealed partial class WindowsImageTreeView : UserControl
{
    /// <summary>Creates the view and loads its compiled XAML.<para>创建视图并加载其编译后的 XAML。</para></summary>
    public WindowsImageTreeView() => InitializeComponent();
}