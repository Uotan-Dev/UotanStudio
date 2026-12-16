using UotanStudio.Core;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.Firmware.Application.Formats;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Reflection guard that fails when a concrete format handler exists in the Firmware assembly but
/// is never published by <see cref="FirmwareFormatRegistry.RegisterAll"/>, so new handlers cannot be
/// written without being wired into detection.
/// <para>反射守卫用例：当 Firmware 程序集中存在具体格式处理器却未被 <see cref="FirmwareFormatRegistry.RegisterAll"/>
/// 发布时使测试失败，从而防止新写的处理器未接入检测链路。</para>
/// </summary>
/// <remarks>
/// Handlers registered from outside the assembled projects are test doubles; the phantom check only covers the
/// assemblies that own the bundled handlers, so a fixture registration cannot fail the guard.
/// <para>从被组装项目之外注册的处理器属于测试替身；幽灵检查只覆盖拥有内置处理器的程序集，
/// 因此测试夹具的注册不会让本门禁失败。</para>
/// </remarks>
[Collection("Workspace state")]
public class FirmwareFormatRegistryTests
{
    private static readonly Type[] IntentionallyUnregisteredHandlers =
    [
    ];

    [Fact]
    public void FirmwareFormatRegistry_RegistersEveryBundledHandler()
    {
        FirmwareFormatRegistry.RegisterAll();

        var bundledAssemblies = new[]
            { typeof(FirmwareFormatRegistry).Assembly, typeof(ErofsFormatHandler).Assembly };
        var bundledHandlers = bundledAssemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false, IsNested: false }
                        && typeof(IReadonlyFormatHandler).IsAssignableFrom(t))
            .ToHashSet();

        var registeredHandlers = FormatDetector.RegisteredHandlers
            .Select(h => h.GetType())
            .ToHashSet();

        var unregistered = bundledHandlers
            .Except(IntentionallyUnregisteredHandlers)
            .Except(registeredHandlers)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();
        Assert.True(unregistered.Length == 0,
            "Handler types implement IReadonlyFormatHandler but are not registered: "
            + string.Join(", ", unregistered.Select(t => t!.FullName)));

        var phantom = registeredHandlers
            .Where(type => bundledAssemblies.Contains(type.Assembly))
            .Except(bundledHandlers)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();
        Assert.True(phantom.Length == 0,
            "Registered instances are not concrete bundled handler types: "
            + string.Join(", ", phantom.Select(t => t!.FullName)));
    }
}