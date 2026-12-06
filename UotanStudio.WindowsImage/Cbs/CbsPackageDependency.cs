namespace UotanStudio.WindowsImage.Cbs;

/// <summary>Describes one CBS package dependency. <para>描述一个 CBS 包依赖。</para></summary>
public sealed record CbsPackageDependency(string Name, string? Version, string? Architecture, string? Language);
