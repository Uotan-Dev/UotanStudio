using System.Xml.Linq;
using UotanStudio.Locale;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services;
using UotanStudio.Services.Interactions;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class InteractionDisplayFormattingTests
{
    [Fact]
    public void FormatValue_CommonValues_UsesBoundedDisplayText()
    {
        Assert.Equal(string.Empty, InteractionNodeRules.FormatValue(null));
        Assert.Equal("hello", InteractionNodeRules.FormatValue("hello"));
        Assert.Equal("42", InteractionNodeRules.FormatValue(42));
        Assert.Equal("12.5", InteractionNodeRules.FormatValue(12.5d));
        Assert.Equal(NodeValueFormatter.Describe(true, null), InteractionNodeRules.FormatValue(true));
        Assert.Equal("4 B", InteractionNodeRules.FormatValue(new byte[4]));
        Assert.Equal("a, b", InteractionNodeRules.FormatValue(new[] { "a", "b" }));
        Assert.Equal("1, two", InteractionNodeRules.FormatValue(new object?[] { 1, "two" }));
    }

    [Fact]
    public void FormatValue_LongTextAndManyItems_AreTruncatedToBound()
    {
        var longText = InteractionNodeRules.FormatValue(new string('x', 5000));
        var manyItems = InteractionNodeRules.FormatValue(Enumerable.Range(0, 40).Select(index => index.ToString()).ToArray());

        Assert.Equal(WorkflowInteractionLimits.MaxValueLength, longText.Length);
        Assert.EndsWith("…", longText, StringComparison.Ordinal);
        Assert.InRange(manyItems.Length, 1, WorkflowInteractionLimits.MaxValueLength);
        Assert.Contains(", …", manyItems, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatValue_NestedLists_AreBoundedByDepth()
    {
        object? nested = "leaf";
        for (var depth = 0; depth < 8; depth++)
        {
            nested = new object?[] { nested };
        }

        var text = InteractionNodeRules.FormatValue(nested);

        Assert.Contains("…", text, StringComparison.Ordinal);
        Assert.True(text.Length <= WorkflowInteractionLimits.MaxValueLength);
    }

    [Fact]
    public void ParseButtons_Empty_UsesLocalizedOkDefault()
    {
        var buttons = InteractionNodeRules.ParseButtons("   ");

        var button = Assert.Single(buttons);
        Assert.Equal("ok", button.Id);
        Assert.Equal(LanguageService.Instance.GetString("Interaction_Ok"), button.Label);
        Assert.Equal(WorkflowButtonStyle.Primary, button.Style);
    }

    [Fact]
    public void ParseButtons_CustomLines_TrimIdAndLabel()
    {
        var buttons = InteractionNodeRules.ParseButtons(" yes = Yes \n\n no=No ");

        Assert.Equal(new[] { "yes", "no" }, buttons.Select(button => button.Id).ToArray());
        Assert.Equal(new[] { "Yes", "No" }, buttons.Select(button => button.Label).ToArray());
        Assert.All(buttons, button => Assert.Equal(WorkflowButtonStyle.Default, button.Style));
    }

    [Theory]
    [InlineData("ok=OK\nok=Again")]
    [InlineData("=Missing")]
    [InlineData("id=")]
    [InlineData("bad id=Label")]
    [InlineData("b0=L\nb1=L\nb2=L\nb3=L\nb4=L\nb5=L\nb6=L\nb7=L\nb8=L")]
    public void ParseButtons_InvalidText_ThrowsInvalidDataException(string text)
    {
        Assert.Throws<InvalidDataException>(() => InteractionNodeRules.ParseButtons(text));
    }

    [Fact]
    public void ParseButtons_OverlongTextAndLabel_ThrowInvalidDataException()
    {
        var longLabel = "ok=" + new string('x', WorkflowInteractionLimits.MaxButtonLabelLength + 1);
        var longText = new string('a', WorkflowInteractionLimits.MaxButtonsTextLength + 1);

        Assert.Throws<InvalidDataException>(() => InteractionNodeRules.ParseButtons(longLabel));
        Assert.Throws<InvalidDataException>(() => InteractionNodeRules.ParseButtons(longText));
    }

    [Fact]
    public void Timeout_Value_ConvertsSecondsAndRejectsOutOfRange()
    {
        Assert.Null(InteractionNodeRules.Timeout(null));
        Assert.Null(InteractionNodeRules.Timeout(0d));
        Assert.Equal(TimeSpan.FromSeconds(1.5), InteractionNodeRules.Timeout(1.5d));
        Assert.Equal(TimeSpan.FromSeconds(WorkflowInteractionLimits.MaxTimeoutSeconds),
            InteractionNodeRules.Timeout(WorkflowInteractionLimits.MaxTimeoutSeconds));

        Assert.Throws<InvalidDataException>(() => InteractionNodeRules.Timeout(-1d));
        Assert.Throws<InvalidDataException>(() => InteractionNodeRules.Timeout(double.NaN));
        Assert.Throws<InvalidDataException>(() => InteractionNodeRules.Timeout(WorkflowInteractionLimits.MaxTimeoutSeconds + 1d));
    }

    [Fact]
    public void Progress_Value_ClampsAndHandlesIndeterminate()
    {
        Assert.Equal(0.25d, InteractionNodeRules.Progress(0.25d, false));
        Assert.Equal(1d, InteractionNodeRules.Progress(2d, false));
        Assert.Equal(0d, InteractionNodeRules.Progress(-1d, false));
        Assert.Equal(0d, InteractionNodeRules.Progress(double.NaN, false));
        Assert.Null(InteractionNodeRules.Progress(0.5d, true));
    }

    [Fact]
    public void Title_Empty_UsesLocalizedFallbackAndRejectsOverlongText()
    {
        Assert.Equal(LanguageService.Instance.GetString("Node_UI_Panel_Show"),
            InteractionNodeRules.Title(string.Empty, "Node_UI_Panel_Show"));
        Assert.Equal("Custom", InteractionNodeRules.Title("Custom", "Node_UI_Panel_Show"));
        Assert.Throws<InvalidDataException>(() =>
            InteractionNodeRules.Title(new string('x', WorkflowInteractionLimits.MaxTitleLength + 1), "Node_UI_Panel_Show"));
    }

    [Fact]
    public void PanelComposition_WithRow_ReplacesSameRowAndRejectsOtherKind()
    {
        var panel = WorkflowPanelComposition.Create("Panel");

        panel = panel.WithRow(new WorkflowPanelTextUpdate { RowId = "row", Text = "first" });
        panel = panel.WithRow(new WorkflowPanelTextUpdate { RowId = "row", Text = "second" });

        var row = Assert.IsType<WorkflowPanelTextUpdate>(Assert.Single(panel.Rows));
        Assert.Equal("second", row.Text);
        Assert.Throws<InvalidDataException>(() => panel.WithRow(new WorkflowPanelDividerUpdate { RowId = "row" }));
        Assert.Single(panel.Rows);
    }

    [Fact]
    public void PanelComposition_WithRow_ExceedsRowLimit_ThrowsInvalidDataException()
    {
        var panel = WorkflowPanelComposition.Create("Panel");
        for (var index = 0; index < WorkflowInteractionLimits.MaxPanelRows; index++)
        {
            panel = panel.WithRow(new WorkflowPanelTextUpdate { RowId = "r" + index, Text = "v" });
        }

        Assert.Equal(WorkflowInteractionLimits.MaxPanelRows, panel.Rows.Count);
        Assert.Throws<InvalidDataException>(() =>
            panel.WithRow(new WorkflowPanelTextUpdate { RowId = "overflow", Text = "v" }));
        Assert.Equal(WorkflowInteractionLimits.MaxPanelRows, panel.Rows.Count);
    }

    [Fact]
    public void PanelComposition_CreateAndWithRow_RejectInvalidBounds()
    {
        Assert.Throws<InvalidDataException>(() =>
            WorkflowPanelComposition.Create(new string('x', WorkflowInteractionLimits.MaxTitleLength + 1)));
        var panel = WorkflowPanelComposition.Create("Panel");

        Assert.Throws<InvalidDataException>(() =>
            panel.WithRow(new WorkflowPanelTextUpdate { RowId = "has space", Text = "v" }));
        Assert.Throws<InvalidDataException>(() =>
            panel.WithRow(new WorkflowPanelTextUpdate { RowId = "row", Text = new string('x', WorkflowInteractionLimits.MaxValueLength + 1) }));
        Assert.Empty(panel.Rows);
    }

    [Fact]
    public void NodeRules_IdentifierValidation_RejectsWhitespaceAndOverlongIds()
    {
        Assert.Null(InteractionNodeRules.ValidateRowId(string.Empty));
        Assert.Null(InteractionNodeRules.ValidateRowId("row-1"));
        Assert.Equal(LanguageService.Instance.GetString("Node_UI_Error_InvalidRowId"), InteractionNodeRules.ValidateRowId("has space"));
        Assert.Equal(LanguageService.Instance.GetString("Node_UI_Error_InvalidRowId"),
            InteractionNodeRules.ValidateRowId(new string('x', WorkflowInteractionLimits.MaxIdLength + 1)));
        Assert.Equal(LanguageService.Instance.GetString("Node_UI_Error_ButtonIdRequired"), InteractionNodeRules.ValidateButtonId(" "));
        Assert.Null(InteractionNodeRules.ValidateButtonId("next"));
    }

    [Fact]
    public void InteractionLocale_ResxKeys_MatchKeySetAndBothLanguages()
    {
        var english = ReadResxNames("Interaction.resx");
        var chinese = ReadResxNames("Interaction.zh-CN.resx");

        Assert.Equal(english, chinese);
        Assert.Equal(english, LocaleKeySets.Interaction);
        Assert.All(english, key => Assert.NotEqual(key, LanguageService.Instance.GetString(key)));
    }

    private static string[] ReadResxNames(string module)
    {
        var document = XDocument.Load(Path.Combine(FindRepositoryRoot(), "UotanStudio", "Locale", module));
        return document.Root!.Elements("data")
            .Select(element => element.Attribute("name")?.Value ?? string.Empty)
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "UotanStudio.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The test host is not running from a UotanStudio checkout.");
    }
}