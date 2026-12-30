using System.Globalization;
using System.Text;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services;
using UotanStudio.Services.Interactions;

namespace UotanStudio.Workflow.Nodes;

internal static class InteractionNodeRules
{
    internal static string Title(string value, string fallbackKey)
    {
        WorkflowInteractionLimits.EnsureText(value, "title", WorkflowInteractionLimits.MaxTitleLength);
        return string.IsNullOrWhiteSpace(value) ? LanguageService.Instance.GetString(fallbackKey) : value;
    }

    internal static string Message(object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        WorkflowInteractionLimits.EnsureText(text, "message", WorkflowInteractionLimits.MaxMessageLength);
        return text;
    }

    internal static string Label(object? value, string fallback)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        WorkflowInteractionLimits.EnsureText(text, "label", WorkflowInteractionLimits.MaxLabelLength);
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }

    internal static string Text(object? value) => Truncate(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        WorkflowInteractionLimits.MaxValueLength);

    internal static string FormatValue(object? value) => FormatValue(value, 0);

    private static string FormatValue(object? value, int depth)
    {
        var text = value switch
        {
            null => string.Empty,
            string literal => literal,
            byte[] bytes => $"{bytes.Length} B",
            IReadOnlyList<string> list => JoinBounded(list),
            IReadOnlyList<object?> list when depth < 4 => JoinBounded(list.Select(item => FormatValue(item, depth + 1))),
            IReadOnlyList<object?> => "…",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => NodeValueFormatter.Describe(value, null)
        };
        return Truncate(text, WorkflowInteractionLimits.MaxValueLength);
    }

    internal static string RowId(InteractionNodeViewModel node, string configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return node.InstanceId;
        }
        var trimmed = configured.Trim();
        WorkflowInteractionLimits.EnsureId(trimmed, "row ID");
        return trimmed;
    }

    internal static string ButtonId(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidDataException("A panel button needs a non-empty Button ID.");
        }
        var trimmed = configured.Trim();
        WorkflowInteractionLimits.EnsureId(trimmed, "button ID");
        return trimmed;
    }

    internal static WorkflowButtonStyle Style(string text) => text switch
    {
        "Default" => WorkflowButtonStyle.Default,
        "Primary" => WorkflowButtonStyle.Primary,
        "Danger" => WorkflowButtonStyle.Danger,
        _ => throw new InvalidDataException($"Unknown button style '{text}'.")
    };

    internal static WorkflowAlertSeverity Severity(string text) => text switch
    {
        "Info" => WorkflowAlertSeverity.Info,
        "Warning" => WorkflowAlertSeverity.Warning,
        "Error" => WorkflowAlertSeverity.Error,
        _ => throw new InvalidDataException($"Unknown alert severity '{text}'.")
    };

    internal static TimeSpan? Timeout(object? value)
    {
        var seconds = NodeDataUtil.ToDouble(value, 0d);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > WorkflowInteractionLimits.MaxTimeoutSeconds)
        {
            throw new InvalidDataException($"Timeout must be between 0 and {WorkflowInteractionLimits.MaxTimeoutSeconds} seconds.");
        }
        return seconds == 0 ? null : TimeSpan.FromSeconds(seconds);
    }

    internal static double? Progress(object? value, bool indeterminate)
    {
        if (indeterminate)
        {
            return null;
        }
        var number = NodeDataUtil.ToDouble(value, 0d);
        return double.IsFinite(number) ? Math.Clamp(number, 0d, 1d) : 0d;
    }

    internal static IReadOnlyList<WorkflowDialogButton> ParseButtons(string text)
    {
        if (text.Trim().Length == 0)
        {
            return
            [
                new WorkflowDialogButton
                {
                    Id = "ok",
                    Label = LanguageService.Instance.GetString("Interaction_Ok"),
                    Style = WorkflowButtonStyle.Primary
                }
            ];
        }
        WorkflowInteractionLimits.EnsureText(text, "button list", WorkflowInteractionLimits.MaxButtonsTextLength);
        List<WorkflowDialogButton> buttons = [];
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }
            if (buttons.Count >= WorkflowInteractionLimits.MaxButtons)
            {
                throw new InvalidDataException($"A dialog can show at most {WorkflowInteractionLimits.MaxButtons} buttons.");
            }
            var separator = line.IndexOf('=', StringComparison.Ordinal);
            var id = (separator < 0 ? line : line[..separator]).Trim();
            var label = (separator < 0 ? line : line[(separator + 1)..]).Trim();
            WorkflowInteractionLimits.EnsureId(id, "button ID");
            if (label.Length == 0)
            {
                throw new InvalidDataException("A dialog button needs a label.");
            }
            WorkflowInteractionLimits.EnsureButtonLabel(label);
            buttons.Add(new WorkflowDialogButton { Id = id, Label = label });
        }
        if (buttons.Count == 0)
        {
            throw new InvalidDataException("A dialog needs at least one button.");
        }
        if (buttons.Select(button => button.Id).Distinct(StringComparer.Ordinal).Count() != buttons.Count)
        {
            throw new InvalidDataException("Dialog button IDs must be unique.");
        }
        return buttons;
    }

    internal static string? ValidateRowId(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured) || IsValidId(configured.Trim()))
        {
            return null;
        }
        return LanguageService.Instance.GetString("Node_UI_Error_InvalidRowId");
    }

    internal static string? ValidateButtonId(string configured)
    {
        return !string.IsNullOrWhiteSpace(configured) && IsValidId(configured.Trim())
            ? null
            : LanguageService.Instance.GetString("Node_UI_Error_ButtonIdRequired");
    }

    internal static string InitialText(InteractionNodeViewModel node, string title) =>
        Convert.ToString(node.Input.FirstOrDefault(port => port.Title == title)?.InitialValue, CultureInfo.InvariantCulture) ?? string.Empty;

    private static bool IsValidId(string value) =>
        value.Length is > 0 and <= WorkflowInteractionLimits.MaxIdLength
        && value.All(character => !char.IsWhiteSpace(character) && !char.IsControl(character));

    private static string Truncate(string text, int limit) =>
        text.Length <= limit ? text : text[..(limit - 1)] + "…";

    private static string JoinBounded(IEnumerable<string> values)
    {
        StringBuilder builder = new();
        var count = 0;
        foreach (var item in values)
        {
            if (count >= 16)
            {
                builder.Append(builder.Length > 0 ? ", …" : "…");
                break;
            }
            if (builder.Length > 0)
            {
                builder.Append(", ");
            }
            builder.Append(item);
            count++;
            if (builder.Length > WorkflowInteractionLimits.MaxValueLength)
            {
                break;
            }
        }
        return builder.ToString();
    }
}