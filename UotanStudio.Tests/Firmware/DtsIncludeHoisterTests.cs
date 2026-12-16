using UotanStudio.Firmware.Formats.DeviceTree;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class DtsIncludeHoisterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uotan-dts-hoist-" + Guid.NewGuid().ToString("N"));

    public DtsIncludeHoisterTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private const string SocDtsi = """
        / {
            #address-cells = <1>;
            #size-cells = <1>;

            cpus {
                #address-cells = <1>;
                #size-cells = <0>;

                cpu0: cpu@0 {
                    compatible = "acme,cpu";
                    reg = <0x0>;
                };
            };

            intc: interrupt-controller@1000 {
                #interrupt-cells = <1>;
                compatible = "acme,intc";
                reg = <0x1000 0x100>;
            };

            soc {
                compatible = "simple-bus";
                #address-cells = <1>;
                #size-cells = <1>;
                ranges;

                uart0: serial@2000 {
                    compatible = "acme,uart";
                    reg = <0x2000 0x100>;
                    interrupt-parent = <&intc>;
                    status = "disabled";
                };
            };
        };
        """;

    private static string BuildBoard(string status, string extra) => """
        /dts-v1/;

        / {
            #address-cells = <1>;
            #size-cells = <1>;
            model = "acme,board";
            compatible = "acme,board", "acme,soc";

            cpus {
                #address-cells = <1>;
                #size-cells = <0>;

                cpu0: cpu@0 {
                    compatible = "acme,cpu";
                    reg = <0x0>;
                };
            };

            intc: interrupt-controller@1000 {
                #interrupt-cells = <1>;
                compatible = "acme,intc";
                reg = <0x1000 0x100>;
            };

            soc {
                compatible = "simple-bus";
                #address-cells = <1>;
                #size-cells = <1>;
                ranges;

                uart0: serial@2000 {
                    compatible = "acme,uart";
                    reg = <0x2000 0x100>;
                    interrupt-parent = <&intc>;
                    status = "STATUS";
                };
            };

            chosen {
                bootargs = "console=ttyS0,115200";
            };

        EXTRA
        };
        """.Replace("STATUS", status).Replace("EXTRA", extra);

    private (string DtsiPath, string BoardPath, string BoardText) WriteFixture(string status, string extra)
    {
        var dtsiPath = Path.Combine(_root, "soc.dtsi");
        var boardPath = Path.Combine(_root, "board.dts");
        var boardText = BuildBoard(status, extra);
        File.WriteAllText(dtsiPath, SocDtsi);
        File.WriteAllText(boardPath, boardText);
        return (dtsiPath, boardPath, boardText);
    }

    private static byte[] CompileOriginal(string boardText)
    {
        var parsed = DtsFormat.Parse(boardText);
        Assert.NotNull(parsed.Tree);
        return DtbFormat.Write(parsed.Tree!);
    }

    private byte[] CompileHoisted(string dtsText)
    {
        var parsed = DtsFormat.Parse(dtsText, [_root]);
        Assert.True(parsed.IsSuccess, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Tree);
        return DtbFormat.Write(parsed.Tree!);
    }

    [Fact]
    public void HoistFile_SharedSocContent_ProducesVerifiedExactInclude()
    {
        var fixture = WriteFixture("disabled", string.Empty);
        var result = DtsIncludeHoister.HoistFile(fixture.BoardPath, new DtsIncludeHoistOptions { DtsiPath = fixture.DtsiPath });

        Assert.True(result.IsVerified, result.VerificationFailure);
        Assert.True(result.IsExact);
        Assert.StartsWith("#include \"soc.dtsi\"", result.DtsText, StringComparison.Ordinal);
        Assert.Contains("/cpus", result.HoistedNodePaths);
        Assert.Contains("/interrupt-controller@1000", result.HoistedNodePaths);
        Assert.Contains("#address-cells", result.HoistedRootProperties);
        Assert.Equal(CompileOriginal(fixture.BoardText), CompileHoisted(result.DtsText));
    }

    [Fact]
    public void HoistFile_BoardOverride_KeepsOverrideInResidualAndCompilesEqually()
    {
        var fixture = WriteFixture("okay", string.Empty);
        var result = DtsIncludeHoister.HoistFile(fixture.BoardPath, new DtsIncludeHoistOptions { DtsiPath = fixture.DtsiPath });

        Assert.True(result.IsVerified, result.VerificationFailure);
        Assert.Contains("status = \"okay\"", result.DtsText);
        Assert.DoesNotContain("/soc", result.HoistedNodePaths);
        Assert.Equal(CompileOriginal(fixture.BoardText), CompileHoisted(result.DtsText));
    }

    [Fact]
    public void HoistFile_ResidualReferenceToHoistedNode_EmitsPathReference()
    {
        var fixture = WriteFixture("disabled", "extra { ref = <&intc>; };");
        var result = DtsIncludeHoister.HoistFile(fixture.BoardPath, new DtsIncludeHoistOptions { DtsiPath = fixture.DtsiPath });

        Assert.True(result.IsVerified, result.VerificationFailure);
        Assert.Contains("&{/interrupt-controller@1000}", result.DtsText);
        Assert.Equal(CompileOriginal(fixture.BoardText), CompileHoisted(result.DtsText));
    }

    [Fact]
    public void Hoist_DtsiContributesContentMissingFromDts_ReportsErrorAndReturnsInput()
    {
        var boardPath = Path.Combine(_root, "board.dts");
        var dtsiPath = Path.Combine(_root, "soc.dtsi");
        var boardText = "/dts-v1/;\n/ { model = \"acme\"; };\n";
        var dtsiText = """/ { extra-prop = <0x1>; };\n""";
        File.WriteAllText(boardPath, boardText);
        File.WriteAllText(dtsiPath, dtsiText);

        var result = DtsIncludeHoister.HoistFile(boardPath, new DtsIncludeHoistOptions { DtsiPath = dtsiPath });

        Assert.False(result.IsVerified);
        Assert.Equal(boardText, result.DtsText);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DtsPreprocessSeverity.Error);
    }

    [Fact]
    public void Hoist_RootPropertiesDisabled_KeepsRootPropertiesInDts()
    {
        var fixture = WriteFixture("disabled", string.Empty);
        var options = new DtsIncludeHoistOptions { DtsiPath = fixture.DtsiPath, HoistRootProperties = false };
        var result = DtsIncludeHoister.HoistFile(fixture.BoardPath, options);

        Assert.True(result.IsVerified, result.VerificationFailure);
        Assert.Empty(result.HoistedRootProperties);
        Assert.Contains("#address-cells = <0x01>", result.DtsText);
        Assert.Equal(CompileOriginal(fixture.BoardText), CompileHoisted(result.DtsText));
    }

    [Fact]
    public void Hoist_CustomOperandAndAngleBrackets_AreEmitted()
    {
        var fixture = WriteFixture("disabled", string.Empty);
        var options = new DtsIncludeHoistOptions
        {
            DtsiPath = fixture.DtsiPath,
            IncludeOperand = "shared/soc.dtsi",
            UseAngleBrackets = true
        };
        var result = DtsIncludeHoister.HoistFile(fixture.BoardPath, options);

        Assert.StartsWith("#include <shared/soc.dtsi>", result.DtsText, StringComparison.Ordinal);
        Assert.True(result.IsVerified, result.VerificationFailure);
    }

    [Fact]
    public void Hoist_EmptyDtsiPath_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => DtsIncludeHoister.Hoist("/ { };\n", new DtsIncludeHoistOptions()));
    }

    [Fact]
    public void Hoist_MissingDtsi_ThrowsFileNotFoundException()
    {
        var missing = Path.Combine(_root, "missing.dtsi");
        Assert.Throws<FileNotFoundException>(() => DtsIncludeHoister.Hoist("/ { };\n", new DtsIncludeHoistOptions { DtsiPath = missing }));
    }
}