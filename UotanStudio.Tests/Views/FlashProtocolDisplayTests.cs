using System.Xml.Linq;
using Avalonia.Controls;
using UotanStudio.Models;
using UotanStudio.Tests.Architecture;
using UotanStudio.Views.Behaviors;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashProtocolDisplayTests
{
    [Fact]
    public void ProtocolPanelsHost_UsesSettingsOrderAndVisibilityAcrossRefreshes()
    {
        var document = XDocument.Load(Path.Combine(RepositoryLayout.LocateRoot(), "UotanStudio", "Views", "Flash", "FlashView.axaml"));
        var host = document.Descendants().Single(e => (string?)e.Attribute("Name") == "ProtocolPanelsHost");
        Assert.Equal("{Binding FlashProtocolDisplay}", host.Attributes().Single(a => a.Name.LocalName == "FlashProtocolDisplayBehavior.Display").Value);
        var sections = host.Elements().Where(e => e.Name.LocalName == "Expander").ToArray();
        Assert.Equal(FlashProtocolCatalog.DefaultOrder.Select(key => $"{{DynamicResource {FlashProtocolCatalog.GetTitleKey(key)}}}"),
            sections.Select(e => (string?)e.Attribute("Header")));
        Assert.Equal("ImageExpander", (string?)host.ElementsAfterSelf().First().Attribute("Name"));

        var panel = new StackPanel();
        var controls = sections.Select(e => new Expander { Name = (string?)e.Attribute("Name") }).ToArray();
        foreach (var control in controls)
        {
            panel.Children.Add(control);
        }
        var custom = FlashProtocolCatalog.CreateDefaultDisplay();
        custom.Reverse();
        custom.Single(item => item.Key == FlashProtocolCatalog.Tegra).Visible = false;
        FlashProtocolDisplayBehavior.SetDisplay(panel, custom);
        Assert.Equal(controls.Reverse().Select(c => c.Name), panel.Children.Select(c => c.Name));
        Assert.Equal("NvidiaExpander", Assert.Single(controls, c => !c.IsVisible).Name);

        FlashProtocolDisplayBehavior.SetDisplay(panel, FlashProtocolCatalog.CreateDefaultDisplay());
        Assert.Equal(controls, panel.Children.Cast<Expander>());
        Assert.All(controls, c => Assert.True(c.IsVisible));
    }
}