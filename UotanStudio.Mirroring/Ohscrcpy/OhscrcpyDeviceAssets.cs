using UotanStudio.Assets;

namespace UotanStudio.Mirroring.Ohscrcpy;

internal static class OhscrcpyDeviceAssets
{
    private static readonly Lazy<string> Materialized =
        new(static () => AssetStore.Materialize(AssetCatalog.Mirroring), LazyThreadSafetyMode.ExecutionAndPublication);

    internal static string RuntimeDirectory => Materialized.Value;
}