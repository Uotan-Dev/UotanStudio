namespace UotanStudio.WindowsImage.Drivers;

/// <summary>Describes a bounded offline driver injection request. <para>描述有界的离线驱动注入请求。</para></summary>
public sealed record DriverInjectionRequest
{
    /// <summary>Gets the root of the offline Windows image. <para>获取离线 Windows 映像根目录。</para></summary>
    public required string ImageRoot { get; init; }
    /// <summary>Gets the driver package paths. <para>获取驱动包路径。</para></summary>
    public required IReadOnlyList<string> DriverPackages { get; init; }
    /// <summary>Gets whether boot-critical drivers are allowed. <para>获取是否允许启动关键驱动。</para></summary>
    public bool AllowBootCritical { get; init; }
    /// <summary>Gets an optional offline SYSTEM hive path, relative to ImageRoot or absolute inside it. <para>获取可选的离线 SYSTEM hive 路径，可相对 ImageRoot 或位于其内部。</para></summary>
    public string? SystemHivePath { get; init; }
}

/// <summary>Defines a managed offline driver injection operation. <para>定义托管的离线驱动注入操作。</para></summary>
public interface IDriverInjector
{
    /// <summary>Validates a driver injection request without changing the image. <para>校验驱动注入请求且不修改映像。</para></summary>
    void Validate(DriverInjectionRequest request);
    /// <summary>Injects validated driver packages into an offline image. <para>将已校验的驱动包注入离线映像。</para></summary>
    Task InjectAsync(DriverInjectionRequest request, CancellationToken cancellationToken = default);
}
