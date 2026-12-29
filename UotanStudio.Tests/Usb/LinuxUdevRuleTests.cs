using System.Globalization;
using System.Text.RegularExpressions;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using Xunit;

namespace UotanStudio.Tests.Usb;

public sealed class LinuxUdevRuleTests
{
    private static readonly Regex VendorPattern = new(@"ATTR\{idVendor\}(==|!=)""([0-9a-fA-F?*]+)""", RegexOptions.CultureInvariant);
    private static readonly Regex ProductPattern = new(@"ATTR\{idProduct\}(==|!=)""([0-9a-fA-F?*]+)""", RegexOptions.CultureInvariant);

    [Fact]
    public void RuleContent_BootPortTableEntries_AreAllCovered()
    {
        foreach (var entry in BootPortTable.Entries)
        {
            Assert.True(RuleMatches(entry.VendorId, entry.ProductId),
                $"{entry.VendorId:X4}:{entry.ProductId:X4} ({entry.ProtocolToken}) has no udev rule.");
        }
    }

    [Fact]
    public void RuleContent_NvidiaRcmProductIds_AreAllCovered()
    {
        foreach (var productId in NvidiaRcmRule.KnownRcmProductIds)
        {
            Assert.True(RuleMatches(NvidiaRcmRule.NvidiaVendorId, productId),
                $"0955:{productId:X4} has no udev rule.");
        }

        Assert.True(RuleMatches(NvidiaRcmRule.NvidiaVendorId, 0x7835));
    }

    [Fact]
    public void RuleContent_RockchipSpacemiTAndDiagPorts_AreCovered()
    {
        foreach (var productId in RockchipBootromRule.KnownBootromProductIds)
        {
            Assert.True(RuleMatches(RockchipBootromRule.RockchipVendorId, productId),
                $"2207:{productId:X4} has no udev rule.");
        }

        Assert.False(RuleMatches(RockchipBootromRule.RockchipVendorId, 0x0000));
        Assert.False(RuleMatches(RockchipBootromRule.RockchipVendorId, 0x0010));
        Assert.True(RuleMatches(SpacemiTConstants.UsbVendorId, SpacemiTConstants.UsbProductId));
        Assert.True(RuleMatches(QualcommDiagProfile.VendorId, QualcommDiagProfile.ProductId));
    }

    private static bool RuleMatches(ushort vendorId, ushort productId)
    {
        var vendor = vendorId.ToString("x4", CultureInfo.InvariantCulture);
        var product = productId.ToString("x4", CultureInfo.InvariantCulture);
        return LinuxUdevDeviceAccess.RuleContent.Split('\n').Any(line =>
        {
            if (!line.Contains("SUBSYSTEM==\"usb\"", StringComparison.Ordinal))
            {
                return false;
            }

            var vendorMatch = VendorPattern.Match(line);
            var productMatch = ProductPattern.Match(line);
            if (!vendorMatch.Success || !productMatch.Success)
            {
                return false;
            }

            return Compare(vendorMatch, vendor) && Compare(productMatch, product);
        });
    }

    private static bool Compare(Match match, string value)
    {
        var matched = GlobMatches(match.Groups[2].Value, value);
        return (match.Groups[1].Value == "==") == matched;
    }

    private static bool GlobMatches(string pattern, string value)
    {
        var expression = "^" + Regex.Escape(pattern)
            .Replace("\\?", "[0-9a-f]")
            .Replace("\\*", "[0-9a-f]*") + "$";
        return Regex.IsMatch(value, expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}