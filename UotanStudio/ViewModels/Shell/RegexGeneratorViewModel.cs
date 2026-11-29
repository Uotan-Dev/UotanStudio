using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.RegexInfer;

namespace UotanStudio.ViewModels.Shell;

/// <summary>
/// View model for the regular expression generator window.
/// <para>正则表达式生成器窗口的视图模型。</para>
/// </summary>
public sealed partial class RegexGeneratorViewModel : ObservableObject
{
    /// <summary>
    /// Source data to infer the pattern from.
    /// <para>用于推导模式的原始数据。</para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerate))]
    private string _sourceText = string.Empty;

    /// <summary>
    /// Target content to find within the source data.
    /// <para>在原始数据中待查找的目标内容。</para>
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerate))]
    private string _findContent = string.Empty;

    /// <summary>
    /// Generated regular expression pattern.
    /// <para>生成的正则表达式模式。</para>
    /// </summary>
    [ObservableProperty]
    private string _pattern = string.Empty;

    /// <summary>
    /// Short-lived "copied" confirmation shown next to the pattern title.
    /// <para>显示在正则表达式标题旁的「已复制」确认提示。</para>
    /// </summary>
    public CopyFeedback Copied { get; } = new();

    /// <summary>
    /// Whether "generate" is available: both the source data and the find content must be filled, so the
    /// button stays disabled instead of reporting an empty-input message.
    /// <para>「生成」是否可用：原始数据与查找内容都必须已填写，按钮据此禁用，不再弹出空输入提示。</para>
    /// </summary>
    public bool CanGenerate =>
        !string.IsNullOrWhiteSpace(SourceText) && !string.IsNullOrWhiteSpace(FindContent);

    /// <summary>
    /// Generates a regular expression based on <see cref="SourceText"/> and <see cref="FindContent"/>.
    /// <para>基于 <see cref="SourceText"/> 与 <see cref="FindContent"/> 生成正则表达式。</para>
    /// </summary>
    /// <returns>
    /// <c>true</c> when the find content never occurs in the source data and the escaped literal fallback was
    /// used, so the caller can report it; otherwise <c>false</c>.
    /// <para>查找内容未出现在原始数据中、已回退为转义字面量时返回 <c>true</c>，由调用方提示；否则返回 <c>false</c>。</para>
    /// </returns>
    public bool Generate()
    {
        Copied.Hide();

        if (!CanGenerate)
        {
            return false;
        }

        var targets = FindContent
            .Split(["\r\n", "\r", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (targets.Length == 0)
        {
            targets = [FindContent.Trim()];
        }

        var validTargets = targets.Where(t => SourceText.Contains(t, StringComparison.Ordinal)).ToArray();

        if (validTargets.Length > 0)
        {
            try
            {
                var options = new RegexInferenceOptions
                {
                    PreferAnchors = false,
                    TopResults = 1,
                };
                var candidates = RegexInfer.RegexInfer.Infer(SourceText, validTargets, options);
                if (candidates.Count > 0)
                {
                    Pattern = candidates[0].Pattern;
                    return false;
                }
            }
            catch
            {
            }
        }

        Pattern = Regex.Escape(FindContent);
        return validTargets.Length == 0;
    }
}
