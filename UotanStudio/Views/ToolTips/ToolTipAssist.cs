// Ported from ShadUI (https://github.com/Sylinko/shad-ui), commit 25e463bfe921ac9c41e2f99c60bd6d50e79ff267.
// Tooltip smoothness updates adapted from OpenDevTools.Avalonia (https://github.com/Sylinko/OpenDevTools.Avalonia),
// commit 093f2044d0295a7b4b17acff424343a7bb561d31.
// Copyright (c) 2025 Accountech Business Management Services; Copyright (c) 2026 Sylinko; MIT License.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace UotanStudio.Views.ToolTips;

/// <summary>
/// Provides per-target appearance overrides for morphing tooltips.
/// <para>为变形 Tooltip 提供按目标控件覆盖的外观属性。</para>
/// </summary>
public static class ToolTipAssist
{
    /// <summary>
    /// Defines the maximum width of the tooltip displayed for the target control.
    /// <para>定义目标控件所显示 Tooltip 的最大宽度。</para>
    /// </summary>
    public static readonly AttachedProperty<double> MaxWidthProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("MaxWidth", typeof(ToolTipAssist), defaultValue: double.NaN);

    /// <summary>
    /// Defines the maximum height of the tooltip displayed for the target control.
    /// <para>定义目标控件所显示 Tooltip 的最大高度。</para>
    /// </summary>
    public static readonly AttachedProperty<double> MaxHeightProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("MaxHeight", typeof(ToolTipAssist), defaultValue: double.NaN);

    /// <summary>
    /// Defines the content padding of the tooltip displayed for the target control.
    /// <para>定义目标控件所显示 Tooltip 的内容内边距。</para>
    /// </summary>
    public static readonly AttachedProperty<Thickness?> PaddingProperty =
        AvaloniaProperty.RegisterAttached<Control, Thickness?>("Padding", typeof(ToolTipAssist));

    /// <summary>
    /// Defines the content template of the tooltip displayed for the target control.
    /// <para>定义目标控件所显示 Tooltip 的内容模板。</para>
    /// </summary>
    public static readonly AttachedProperty<IDataTemplate?> ContentTemplateProperty =
        AvaloniaProperty.RegisterAttached<Control, IDataTemplate?>("ContentTemplate", typeof(ToolTipAssist));

    /// <summary>
    /// Gets the maximum width override for the tooltip of <paramref name="control"/>.
    /// <para>获取 <paramref name="control"/> 的 Tooltip 最大宽度覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <returns>The configured width, or <see cref="double.NaN"/> when no override is set.<para>配置的宽度；未设置时为 <see cref="double.NaN"/>。</para></returns>
    public static double GetMaxWidth(Control control) => control.GetValue(MaxWidthProperty);

    /// <summary>
    /// Sets the maximum width override for the tooltip of <paramref name="control"/>.
    /// <para>设置 <paramref name="control"/> 的 Tooltip 最大宽度覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <param name="value">The maximum width in DIPs.<para>以 DIP 为单位的最大宽度。</para></param>
    public static void SetMaxWidth(Control control, double value) => control.SetValue(MaxWidthProperty, value);

    /// <summary>
    /// Gets the maximum height override for the tooltip of <paramref name="control"/>.
    /// <para>获取 <paramref name="control"/> 的 Tooltip 最大高度覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <returns>The configured height, or <see cref="double.NaN"/> when no override is set.<para>配置的高度；未设置时为 <see cref="double.NaN"/>。</para></returns>
    public static double GetMaxHeight(Control control) => control.GetValue(MaxHeightProperty);

    /// <summary>
    /// Sets the maximum height override for the tooltip of <paramref name="control"/>.
    /// <para>设置 <paramref name="control"/> 的 Tooltip 最大高度覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <param name="value">The maximum height in DIPs.<para>以 DIP 为单位的最大高度。</para></param>
    public static void SetMaxHeight(Control control, double value) => control.SetValue(MaxHeightProperty, value);

    /// <summary>
    /// Gets the content padding override for the tooltip of <paramref name="control"/>.
    /// <para>获取 <paramref name="control"/> 的 Tooltip 内容内边距覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <returns>The configured padding, or null when no override is set.<para>配置的内边距；未设置时为 null。</para></returns>
    public static Thickness? GetPadding(Control control) => control.GetValue(PaddingProperty);

    /// <summary>
    /// Sets the content padding override for the tooltip of <paramref name="control"/>.
    /// <para>设置 <paramref name="control"/> 的 Tooltip 内容内边距覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <param name="value">The content padding, or null to use the theme padding.<para>内容内边距；为 null 时使用主题内边距。</para></param>
    public static void SetPadding(Control control, Thickness? value) => control.SetValue(PaddingProperty, value);

    /// <summary>
    /// Gets the content template override for the tooltip of <paramref name="control"/>.
    /// <para>获取 <paramref name="control"/> 的 Tooltip 内容模板覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <returns>The configured template, or null when no override is set.<para>配置的模板；未设置时为 null。</para></returns>
    public static IDataTemplate? GetContentTemplate(Control control) => control.GetValue(ContentTemplateProperty);

    /// <summary>
    /// Sets the content template override for the tooltip of <paramref name="control"/>.
    /// <para>设置 <paramref name="control"/> 的 Tooltip 内容模板覆盖值。</para>
    /// </summary>
    /// <param name="control">The hovered target control.<para>被悬停的目标控件。</para></param>
    /// <param name="value">The content template, or null to use the wrapper template.<para>内容模板；为 null 时使用外层 ToolTip 的模板。</para></param>
    public static void SetContentTemplate(Control control, IDataTemplate? value) => control.SetValue(ContentTemplateProperty, value);
}