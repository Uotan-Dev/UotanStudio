using System.Text.RegularExpressions;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Guards the arrival-shape rule that keeps a boot-protocol serial download port usable inside its short window:
/// a COM-port arrival must be opened as a serial shape, never as a USB device path.
/// </summary>
public partial class ArrivalShapeGuardTests
{
    /// <summary>
    /// Asserts the UNISOC arrival path decides its shape from the address, so a bare COM port reaches
    /// PrepareSerialArrival and spends the Boot ROM's two-second CHECK_BAUD window.
    /// </summary>
    [Fact]
    public void UnisocArrival_CompPortAddress_OpensAsSerialShape()
    {
        var offenders = new List<string>();
        foreach (var (path, content) in RepositoryLayout.SourceFiles("UotanStudio"))
        {
            if (!path.EndsWith("DeviceMonitorService.Arrivals.cs", StringComparison.Ordinal))
            {
                continue;
            }

            offenders.AddRange(RepositoryLayout.Matches(path, content, HardcodedUnisocPathPattern()));
        }

        Assert.True(offenders.Count == 0,
            "A UNISOC COM-port arrival must not be forced to DeviceArrivalKind.UsbDevicePath:\n" +
            string.Join("\n", offenders));
    }

    /// <summary>Asserts the pattern catches the hardcoded shape and accepts the conditional one.</summary>
    [Fact]
    public void HardcodedUnisocPathPattern_Synthetic_SeparatesBothShapes()
    {
        const string hardcoded = "Kind = DeviceArrivalKind.UsbDevicePath,";
        const string conditional = "? DeviceArrivalKind.SerialPort";
        Assert.Single(RepositoryLayout.Matches("sample.cs", hardcoded, HardcodedUnisocPathPattern()));
        Assert.Empty(RepositoryLayout.Matches("sample.cs", conditional, HardcodedUnisocPathPattern()));
    }

    /// <summary>
    /// Matches a hardcoded <c>Kind = DeviceArrivalKind.UsbDevicePath,</c> assignment on one line, the shape a
    /// UNISOC COM-port arrival must never carry because it would bypass the serial CHECK_BAUD preparation.
    /// </summary>
    [GeneratedRegex(@"Kind\s*=\s*DeviceArrivalKind\.UsbDevicePath\s*,",
        RegexOptions.CultureInvariant)]
    private static partial Regex HardcodedUnisocPathPattern();
}