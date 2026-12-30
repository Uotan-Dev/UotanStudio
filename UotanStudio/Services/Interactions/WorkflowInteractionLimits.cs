using UotanStudio.Pipeline.Projects.Interactions;

namespace UotanStudio.Services.Interactions;

internal static class WorkflowInteractionLimits
{
    internal const int MaxTitleLength = 1024;
    internal const int MaxMessageLength = 16384;
    internal const int MaxLabelLength = 1024;
    internal const int MaxValueLength = 4096;
    internal const int MaxIdLength = 128;
    internal const int MaxButtons = 8;
    internal const int MaxButtonLabelLength = 256;
    internal const int MaxButtonsTextLength = 4096;
    internal const int MaxPanelRows = 256;
    internal const int MaxPanelEvents = 32;
    internal const double MaxTimeoutSeconds = 86400d;

    internal static void EnsureText(string value, string name, int limit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > limit)
        {
            throw new InvalidDataException($"The interaction {name} exceeds {limit} characters.");
        }
    }

    internal static void EnsureId(string value, string name)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxIdLength)
        {
            throw new InvalidDataException($"The interaction {name} must be 1 to {MaxIdLength} characters.");
        }
        foreach (var character in value)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                throw new InvalidDataException($"The interaction {name} must not contain whitespace or control characters.");
            }
        }
    }

    internal static void EnsureButtonLabel(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxButtonLabelLength)
        {
            throw new InvalidDataException($"A button label must be 1 to {MaxButtonLabelLength} non-blank characters.");
        }
    }

    internal static void ValidateTimeout(TimeSpan? timeout)
    {
        if (timeout is { } value && (value <= TimeSpan.Zero || value.TotalMilliseconds > uint.MaxValue - 1))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Invalid interaction timeout.");
        }
    }

    internal static void ValidatePanelRequest(WorkflowPanelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureText(request.Title, "title", MaxTitleLength);
        ValidateTimeout(request.Timeout);
        if (request.Rows is null)
        {
            throw new InvalidDataException("The display panel rows must not be null.");
        }
        if (request.Rows.Count > MaxPanelRows)
        {
            throw new InvalidDataException($"A display panel can hold at most {MaxPanelRows} rows.");
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (var row in request.Rows)
        {
            ValidatePanelUpdate(row);
            if (!ids.Add(row.RowId))
            {
                throw new InvalidDataException("Display panel row IDs must be unique.");
            }
        }
    }

    internal static void ValidatePanelEvent(WorkflowPanelEvent result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!Enum.IsDefined(result.Kind))
        {
            throw new InvalidDataException("Unknown panel event kind.");
        }
        if (result.Kind == WorkflowPanelEventKind.Button)
        {
            EnsureId(result.ButtonId, "button ID");
        }
        else if (result.ButtonId.Length != 0)
        {
            throw new InvalidDataException("The interaction host returned a button ID for a non-button panel event.");
        }
    }

    internal static void ValidatePanelUpdate(WorkflowPanelUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        EnsureId(update.RowId, "row ID");
        switch (update)
        {
            case WorkflowPanelTextUpdate text:
                EnsureText(text.Label, "label", MaxLabelLength);
                EnsureText(text.Text, "text", MaxValueLength);
                break;
            case WorkflowPanelProgressUpdate progress:
                EnsureText(progress.Label, "label", MaxLabelLength);
                EnsureText(progress.Message, "message", MaxMessageLength);
                if (progress.Progress is { } value && (!double.IsFinite(value) || value is < 0 or > 1))
                {
                    throw new InvalidDataException("Panel progress must be between 0 and 1.");
                }
                break;
            case WorkflowPanelButtonUpdate button:
                EnsureText(button.Label, "button label", MaxButtonLabelLength);
                if (!Enum.IsDefined(button.Style))
                {
                    throw new InvalidDataException("Unknown button style.");
                }
                break;
            case WorkflowPanelDividerUpdate:
                break;
            default:
                throw new InvalidDataException("Unknown panel update.");
        }
    }

    internal static void ValidateDialogRequest(WorkflowDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureText(request.Title, "title", MaxTitleLength);
        EnsureText(request.Message, "message", MaxMessageLength);
        ValidateTimeout(request.Timeout);
        if (request.Buttons is null || request.Buttons.Count is 0 or > MaxButtons)
        {
            throw new InvalidDataException($"A dialog needs 1 to {MaxButtons} buttons.");
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (var button in request.Buttons)
        {
            if (button is null)
            {
                throw new InvalidDataException("A dialog button must not be null.");
            }
            EnsureId(button.Id, "button ID");
            EnsureButtonLabel(button.Label);
            if (!ids.Add(button.Id))
            {
                throw new InvalidDataException("Dialog button IDs must be unique.");
            }
            if (!Enum.IsDefined(button.Style))
            {
                throw new InvalidDataException("Unknown button style.");
            }
        }
    }

    internal static void ValidateAlertRequest(WorkflowAlertRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Severity))
        {
            throw new InvalidDataException("Unknown alert severity.");
        }
        EnsureText(request.Title, "title", MaxTitleLength);
        EnsureText(request.Message, "message", MaxMessageLength);
    }

    internal static void ValidateProgressRequest(WorkflowProgressRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureText(request.Title, "title", MaxTitleLength);
        EnsureText(request.Message, "message", MaxMessageLength);
        if (request.Progress is { } value && (!double.IsFinite(value) || value is < 0 or > 1))
        {
            throw new InvalidDataException("Progress must be between 0 and 1 or indeterminate.");
        }
    }
}