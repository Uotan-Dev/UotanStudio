namespace UotanStudio.Models;

/// <summary>
/// Catalog of open-source project entries, static and read-only.
/// <para>开源项目条目清单，静态且只读。</para>
/// </summary>
public static class OpenSourceProjects
{
    /// <summary>
    /// Gets the open-source project catalog.
    /// <para>获取开源项目清单。</para>
    /// </summary>
    /// <value>The open-source project entries.<para>开源项目条目列表。</para></value>
    public static IReadOnlyList<OpenSourceProject> All { get; } =
    [
        new OpenSourceProject
        {
            Name = "Avalonia",
            DescriptionKey = "About_Project_Avalonia",
            RepositoryUrl = "https://github.com/AvaloniaUI/Avalonia",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md",
            AuthorName = "AvaloniaUI",
            AuthorGitHubUrl = "https://github.com/AvaloniaUI"
        },
        new OpenSourceProject
        {
            Name = "AvaloniaEdit",
            DescriptionKey = "About_Project_AvaloniaEdit",
            RepositoryUrl = "https://github.com/AvaloniaUI/AvaloniaEdit",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/AvaloniaUI/AvaloniaEdit/blob/master/LICENSE",
            AuthorName = "AvaloniaUI",
            AuthorGitHubUrl = "https://github.com/AvaloniaUI"
        },
        new OpenSourceProject
        {
            Name = "Avalonia.Controls.DataGrid",
            DescriptionKey = "About_Project_AvaloniaDataGrid",
            RepositoryUrl = "https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid/blob/main/licence.md",
            AuthorName = "AvaloniaUI",
            AuthorGitHubUrl = "https://github.com/AvaloniaUI"
        },
        new OpenSourceProject
        {
            Name = "Dock",
            DescriptionKey = "About_Project_Dock",
            RepositoryUrl = "https://github.com/wieslawsoltes/Dock",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/wieslawsoltes/Dock/blob/master/LICENSE.TXT",
            AuthorName = "Wiesław Šoltés",
            AuthorGitHubUrl = "https://github.com/wieslawsoltes"
        },
        new OpenSourceProject
        {
            Name = "Semi.Avalonia",
            DescriptionKey = "About_Project_SemiAvalonia",
            RepositoryUrl = "https://github.com/irihitech/Semi.Avalonia",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/irihitech/Semi.Avalonia/blob/main/LICENSE",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "Semi.Avalonia.DataGrid",
            DescriptionKey = "About_Project_SemiAvaloniaDataGrid",
            RepositoryUrl = "https://github.com/irihitech/Semi.Avalonia",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/irihitech/Semi.Avalonia/blob/main/LICENSE",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "Semi.Avalonia.AvaloniaEdit",
            DescriptionKey = "About_Project_SemiAvaloniaAvaloniaEdit",
            RepositoryUrl = "",
            LicenseName = "Proprietary (IRIHI EULA)",
            LicenseUrl = "https://www.nuget.org/packages/Semi.Avalonia.AvaloniaEdit/12.0.0",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "Semi.Avalonia.Dock",
            DescriptionKey = "About_Project_SemiAvaloniaDock",
            RepositoryUrl = "",
            LicenseName = "Proprietary (IRIHI EULA)",
            LicenseUrl = "https://www.nuget.org/packages/Semi.Avalonia.Dock/12.0.0.2",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "Irihi.Ursa",
            DescriptionKey = "About_Project_IrihiUrsa",
            RepositoryUrl = "https://github.com/irihitech/Ursa.Avalonia",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/irihitech/Ursa.Avalonia/blob/main/LICENSE",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "Irihi.Iconica.TDesign",
            DescriptionKey = "About_Project_IrihiIconicaTDesign",
            RepositoryUrl = "https://github.com/irihitech/Irihi.Iconica",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/irihitech/Irihi.Iconica/blob/main/LICENSE",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "NodifyM.Avalonia",
            DescriptionKey = "About_Project_NodifyMAvalonia",
            RepositoryUrl = "https://github.com/MakesYT/NodifyM.Avalonia",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/MakesYT/NodifyM.Avalonia/blob/master/LICENSE",
            AuthorName = "Maklith (MakesYT)",
            AuthorGitHubUrl = "https://github.com/Maklith"
        },
        new OpenSourceProject
        {
            Name = "Iciclecreek.Avalonia.Terminal",
            DescriptionKey = "About_Project_IciclecreekTerminal",
            RepositoryUrl = "https://github.com/tomlm/Iciclecreek.Avalonia.Terminal",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/tomlm/Iciclecreek.Avalonia.Terminal/blob/main/LICENSE",
            AuthorName = "Tom Laird-McConnell",
            AuthorGitHubUrl = "https://github.com/tomlm"
        },
        new OpenSourceProject
        {
            Name = "XTerm.NET",
            DescriptionKey = "About_Project_XTermNet",
            RepositoryUrl = "https://github.com/tomlm/XTerm.NET",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/tomlm/XTerm.NET/blob/main/LICENSE",
            AuthorName = "Tom Laird-McConnell",
            AuthorGitHubUrl = "https://github.com/tomlm"
        },
        new OpenSourceProject
        {
            Name = "Porta.Pty",
            DescriptionKey = "About_Project_PortaPty",
            RepositoryUrl = "https://github.com/tomlm/Porta.Pty",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/tomlm/Porta.Pty/blob/main/LICENSE",
            AuthorName = "Tom Laird-McConnell",
            AuthorGitHubUrl = "https://github.com/tomlm"
        },
        new OpenSourceProject
        {
            Name = "Tint",
            DescriptionKey = "About_Project_Tint",
            RepositoryUrl = "https://github.com/sebastienros/tint",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/sebastienros/tint/blob/main/LICENSE",
            AuthorName = "Sébastien Ros",
            AuthorGitHubUrl = "https://github.com/sebastienros"
        },
        new OpenSourceProject
        {
            Name = "Shirasagi0012.SmoothScroll.Avalonia",
            DescriptionKey = "About_Project_SmoothScrollAvalonia",
            RepositoryUrl = "https://github.com/Shirasagi0012/SmoothScroll.Avalonia",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/Shirasagi0012/SmoothScroll.Avalonia/blob/master/LICENSE.txt",
            AuthorName = "Shirasagi0012",
            AuthorGitHubUrl = "https://github.com/Shirasagi0012"
        },
        new OpenSourceProject
        {
            Name = "CommunityToolkit.Mvvm",
            DescriptionKey = "About_Project_CommunityToolkitMvvm",
            RepositoryUrl = "https://github.com/CommunityToolkit/dotnet",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/CommunityToolkit/dotnet/blob/main/LICENSE",
            AuthorName = ".NET Community Toolkit",
            AuthorGitHubUrl = "https://github.com/CommunityToolkit"
        },
        new OpenSourceProject
        {
            Name = "Irihi.Lingua",
            DescriptionKey = "About_Project_IrihiLingua",
            RepositoryUrl = "https://github.com/irihitech/Irihi.Lingua",
            LicenseName = "MIT",
            LicenseUrl = "https://licenses.nuget.org/MIT",
            AuthorName = "IRIHI Technology Co., Ltd.",
            AuthorGitHubUrl = "https://github.com/irihitech"
        },
        new OpenSourceProject
        {
            Name = "Jint",
            DescriptionKey = "About_Project_Jint",
            RepositoryUrl = "https://github.com/sebastienros/jint",
            LicenseName = "BSD-2-Clause",
            LicenseUrl = "https://licenses.nuget.org/BSD-2-Clause",
            AuthorName = "Sebastien Ros and contributors",
            AuthorGitHubUrl = "https://github.com/sebastienros"
        },
        new OpenSourceProject
        {
            Name = "QRCoder",
            DescriptionKey = "About_Project_QrCoder",
            RepositoryUrl = "https://github.com/Shane32/QRCoder",
            LicenseName = "MIT",
            LicenseUrl = "https://licenses.nuget.org/MIT",
            AuthorName = "Raffael Herrmann / Shane Krueger",
            AuthorGitHubUrl = "https://github.com/Shane32"
        },
        new OpenSourceProject
        {
            Name = "Makaretu.Dns.Multicast",
            DescriptionKey = "About_Project_MakaretuDnsMulticast",
            RepositoryUrl = "https://github.com/richardschneider/net-mdns",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/richardschneider/net-mdns/blob/master/LICENSE",
            AuthorName = "Richard Schneider",
            AuthorGitHubUrl = "https://github.com/richardschneider"
        },
        new OpenSourceProject
        {
            Name = "TLS",
            DescriptionKey = "About_Project_Tls",
            RepositoryUrl = "https://github.com/HMBSbige/TLS",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/HMBSbige/TLS/blob/main/LICENSE",
            AuthorName = "HMBSbige",
            AuthorGitHubUrl = "https://github.com/HMBSbige"
        },
        new OpenSourceProject
        {
            Name = "CryptoBase",
            DescriptionKey = "About_Project_CryptoBase",
            RepositoryUrl = "https://github.com/HMBSbige/CryptoBase",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/HMBSbige/CryptoBase/blob/master/LICENSE",
            AuthorName = "HMBSbige",
            AuthorGitHubUrl = "https://github.com/HMBSbige"
        },
        new OpenSourceProject
        {
            Name = "SharpCompress",
            DescriptionKey = "About_Project_SharpCompress",
            RepositoryUrl = "https://github.com/adamhathcock/sharpcompress",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/adamhathcock/sharpcompress/blob/master/LICENSE.txt",
            AuthorName = "Adam Hathcock",
            AuthorGitHubUrl = "https://github.com/adamhathcock"
        },
        new OpenSourceProject
        {
            Name = "LZ4.Managed",
            DescriptionKey = "About_Project_Lz4Managed",
            RepositoryUrl = "https://github.com/azhmur/lz4managed",
            LicenseName = "BSD-2-Clause AND BSD-3-Clause",
            LicenseUrl = "https://github.com/azhmur/lz4managed/blob/master/LICENSE.txt",
            AuthorName = "Anatoly Zhmur",
            AuthorGitHubUrl = "https://github.com/azhmur"
        },
        new OpenSourceProject
        {
            Name = "Lzma.Net",
            DescriptionKey = "About_Project_LzmaNet",
            RepositoryUrl = "https://github.com/zcsizmadia/Lzma.Net",
            LicenseName = "0BSD",
            LicenseUrl = "https://github.com/zcsizmadia/Lzma.Net/blob/main/LICENSE",
            AuthorName = "Zoltan Csizmadia",
            AuthorGitHubUrl = "https://github.com/zcsizmadia"
        },
        new OpenSourceProject
        {
            Name = "ZopfliSharp",
            DescriptionKey = "About_Project_ZopfliSharp",
            RepositoryUrl = "https://github.com/fderenty/ZopfliSharp",
            LicenseName = "Apache-2.0",
            LicenseUrl = "https://github.com/fderenty/ZopfliSharp/blob/main/LICENSE",
            AuthorName = "Frédéric Derenty",
            AuthorGitHubUrl = "https://github.com/fderenty"
        },
        new OpenSourceProject
        {
            Name = "Google.Protobuf",
            DescriptionKey = "About_Project_GoogleProtobuf",
            RepositoryUrl = "https://github.com/protocolbuffers/protobuf",
            LicenseName = "BSD-3-Clause",
            LicenseUrl = "https://github.com/protocolbuffers/protobuf/blob/main/LICENSE",
            AuthorName = "Google",
            AuthorGitHubUrl = "https://github.com/protocolbuffers"
        },
        new OpenSourceProject
        {
            Name = "BsDiff (.NET port)",
            DescriptionKey = "About_Project_BsDiff",
            RepositoryUrl = "https://github.com/LogosBible/bsdiff.net",
            LicenseName = "MIT / BSD-2-Clause (bsdiff)",
            LicenseUrl = "https://licenses.nuget.org/MIT",
            AuthorName = "Logos Bible Software / Colin Percival",
            AuthorGitHubUrl = "https://github.com/LogosBible"
        },
        new OpenSourceProject
        {
            Name = "YamlDotNet",
            DescriptionKey = "About_Project_YamlDotNet",
            RepositoryUrl = "https://github.com/aaubry/YamlDotNet",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/aaubry/YamlDotNet/blob/master/LICENSE.txt",
            AuthorName = "Antoine Aubry",
            AuthorGitHubUrl = "https://github.com/aaubry"
        },
        new OpenSourceProject
        {
            Name = "DiffPlex",
            DescriptionKey = "About_Project_DiffPlex",
            RepositoryUrl = "https://github.com/mmanela/diffplex",
            LicenseName = "Apache-2.0",
            LicenseUrl = "https://github.com/mmanela/diffplex/blob/master/License.txt",
            AuthorName = "Matthew Manela",
            AuthorGitHubUrl = "https://github.com/mmanela"
        },
        new OpenSourceProject
        {
            Name = "DiscUtils (LTRData fork)",
            DescriptionKey = "About_Project_DiscUtils",
            RepositoryUrl = "https://github.com/LTRData/DiscUtils",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/LTRData/DiscUtils/blob/master/LICENSE",
            AuthorName = "LTRData (Kenneth Bell / original DiscUtils)",
            AuthorGitHubUrl = "https://github.com/LTRData"
        },
        new OpenSourceProject
        {
            Name = "RecursiveAI.OneArchive",
            DescriptionKey = "About_Project_OneArchive",
            RepositoryUrl = "https://github.com/recursive-ai-oss/onearchive-csharp",
            LicenseName = "MIT OR Apache-2.0",
            LicenseUrl = "https://licenses.nuget.org/MIT%20OR%20Apache-2.0",
            AuthorName = "Recursive AI, LLC",
            AuthorGitHubUrl = "https://github.com/recursive-ai-oss"
        },
        new OpenSourceProject
        {
            Name = "ModelContextProtocol C# SDK",
            DescriptionKey = "About_Project_ModelContextProtocolSdk",
            RepositoryUrl = "https://github.com/modelcontextprotocol/csharp-sdk",
            LicenseName = "Apache-2.0",
            LicenseUrl = "https://licenses.nuget.org/Apache-2.0",
            AuthorName = "Model Context Protocol / LF Projects",
            AuthorGitHubUrl = "https://github.com/modelcontextprotocol"
        },
        new OpenSourceProject
        {
            Name = "FluentFTP",
            DescriptionKey = "About_Project_FluentFtp",
            RepositoryUrl = "https://github.com/robinrodricks/FluentFTP",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/robinrodricks/FluentFTP/blob/master/LICENSE.TXT",
            AuthorName = "Robin Rodricks, Michael Stiemke and contributors",
            AuthorGitHubUrl = "https://github.com/robinrodricks"
        },
        new OpenSourceProject
        {
            Name = "SshSharp",
            DescriptionKey = "About_Project_SshSharp",
            RepositoryUrl = "https://github.com/zcsizmadia/SshSharp",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/zcsizmadia/SshSharp/blob/main/LICENSE",
            AuthorName = "Zoltan Csizmadia",
            AuthorGitHubUrl = "https://github.com/zcsizmadia"
        },
        new OpenSourceProject
        {
            Name = ".NET Runtime",
            DescriptionKey = "About_Project_DotNetRuntime",
            RepositoryUrl = "https://github.com/dotnet/runtime",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/dotnet/runtime/blob/main/LICENSE.TXT",
            AuthorName = ".NET Foundation",
            AuthorGitHubUrl = "https://github.com/dotnet"
        },
        new OpenSourceProject
        {
            Name = "SkiaSharp",
            DescriptionKey = "About_Project_SkiaSharp",
            RepositoryUrl = "https://github.com/mono/SkiaSharp",
            LicenseName = "MIT / BSD-3-Clause (Skia)",
            LicenseUrl = "https://github.com/mono/SkiaSharp/blob/main/LICENSE.md",
            AuthorName = "Microsoft / Skia",
            AuthorGitHubUrl = "https://github.com/mono"
        },
        new OpenSourceProject
        {
            Name = "HarfBuzzSharp",
            DescriptionKey = "About_Project_HarfBuzzSharp",
            RepositoryUrl = "https://github.com/mono/SkiaSharp",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/mono/SkiaSharp/blob/main/LICENSE.md",
            AuthorName = "Microsoft / HarfBuzz contributors",
            AuthorGitHubUrl = "https://github.com/mono"
        },
        new OpenSourceProject
        {
            Name = "ANGLE",
            DescriptionKey = "About_Project_Angle",
            RepositoryUrl = "https://github.com/AvaloniaUI/angle",
            LicenseName = "BSD-3-Clause",
            LicenseUrl = "https://github.com/AvaloniaUI/angle/blob/avalonia-fork-master/LICENSE",
            AuthorName = "Avalonia Team",
            AuthorGitHubUrl = "https://github.com/AvaloniaUI"
        },
        new OpenSourceProject
        {
            Name = "Microsoft Terminal (ConPTY)",
            DescriptionKey = "About_Project_MicrosoftTerminal",
            RepositoryUrl = "https://github.com/microsoft/terminal",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/microsoft/terminal/blob/main/LICENSE",
            AuthorName = "Microsoft",
            AuthorGitHubUrl = "https://github.com/microsoft"
        },
        new OpenSourceProject
        {
            Name = "Sdcb.SimdCodecs",
            DescriptionKey = "About_Project_SdcbSimdCodecs",
            RepositoryUrl = "https://github.com/sdcb/SimdCodecs",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/sdcb/SimdCodecs/blob/main/LICENSE",
            AuthorName = "sdcb",
            AuthorGitHubUrl = "https://github.com/sdcb"
        },
        new OpenSourceProject
        {
            Name = "ZLinq",
            DescriptionKey = "About_Project_ZLinq",
            RepositoryUrl = "https://github.com/Cysharp/ZLinq",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/Cysharp/ZLinq/blob/main/LICENSE",
            AuthorName = "Cysharp",
            AuthorGitHubUrl = "https://github.com/Cysharp"
        },
        new OpenSourceProject
        {
            Name = "MiSans 字体",
            DescriptionKey = "About_Project_MiSansFont",
            RepositoryUrl = "",
            LicenseName = "Proprietary (MiSans Fonts IP License)",
            LicenseUrl = "https://hyperos.mi.com/font/zh/download/",
            AuthorName = "Xiaomi Inc.",
            AuthorGitHubUrl = "https://hyperos.mi.com/font/"
        },
        new OpenSourceProject
        {
            Name = "JetBrains Mono",
            DescriptionKey = "About_Project_JetBrainsMonoFont",
            RepositoryUrl = "https://github.com/JetBrains/JetBrainsMono",
            LicenseName = "SIL OFL 1.1",
            LicenseUrl = "https://github.com/JetBrains/JetBrainsMono/blob/master/OFL.txt",
            AuthorName = "JetBrains",
            AuthorGitHubUrl = "https://github.com/JetBrains"
        },
        new OpenSourceProject
        {
            Name = "xunit",
            DescriptionKey = "About_Project_Xunit",
            RepositoryUrl = "https://github.com/xunit/xunit",
            LicenseName = "Apache-2.0",
            LicenseUrl = "https://github.com/xunit/xunit/blob/main/LICENSE",
            AuthorName = ".NET Foundation",
            AuthorGitHubUrl = "https://github.com/xunit"
        },
        new OpenSourceProject
        {
            Name = "BenchmarkDotNet",
            DescriptionKey = "About_Project_BenchmarkDotNet",
            RepositoryUrl = "https://github.com/dotnet/BenchmarkDotNet",
            LicenseName = "MIT",
            LicenseUrl = "https://github.com/dotnet/BenchmarkDotNet/blob/master/LICENSE.md",
            AuthorName = ".NET Foundation",
            AuthorGitHubUrl = "https://github.com/dotnet"
        }
    ];
}