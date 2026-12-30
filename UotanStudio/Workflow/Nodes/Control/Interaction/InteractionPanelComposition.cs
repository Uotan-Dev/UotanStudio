using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services.Interactions;

namespace UotanStudio.Workflow.Nodes;

internal sealed class WorkflowPanelComposition
{
    private readonly WorkflowPanelUpdate[] _rows;

    private WorkflowPanelComposition(string title, WorkflowPanelUpdate[] rows)
    {
        Title = title;
        _rows = rows;
    }

    internal string Title { get; }

    internal IReadOnlyList<WorkflowPanelUpdate> Rows => _rows;

    internal static WorkflowPanelComposition Create(string title)
    {
        WorkflowInteractionLimits.EnsureText(title, "title", WorkflowInteractionLimits.MaxTitleLength);
        return new(title, []);
    }

    internal WorkflowPanelComposition WithRow(WorkflowPanelUpdate row)
    {
        ArgumentNullException.ThrowIfNull(row);
        WorkflowInteractionLimits.ValidatePanelUpdate(row);
        var index = Array.FindIndex(_rows, existing => string.Equals(existing.RowId, row.RowId, StringComparison.Ordinal));
        if (index >= 0)
        {
            if (_rows[index].GetType() != row.GetType())
            {
                throw new InvalidDataException($"Panel row '{row.RowId}' already has another row kind.");
            }
            var replaced = (WorkflowPanelUpdate[])_rows.Clone();
            replaced[index] = row;
            return new(Title, replaced);
        }
        if (_rows.Length >= WorkflowInteractionLimits.MaxPanelRows)
        {
            throw new InvalidDataException($"A display panel can hold at most {WorkflowInteractionLimits.MaxPanelRows} rows.");
        }
        var rows = new WorkflowPanelUpdate[_rows.Length + 1];
        Array.Copy(_rows, rows, _rows.Length);
        rows[^1] = row;
        return new(Title, rows);
    }
}