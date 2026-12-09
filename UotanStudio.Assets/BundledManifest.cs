namespace UotanStudio.Assets;

internal static class BundledManifest
{
    private static readonly Lazy<IReadOnlyDictionary<string, AssetBundle>> Parsed =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyDictionary<string, AssetPackInfo>> Packs =
        new(LoadPacks, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static IReadOnlyDictionary<string, AssetBundle> Bundles => Parsed.Value;

    internal static AssetBundle Get(string key) =>
        Bundles.TryGetValue(key, out var bundle) ? bundle : AssetBundle.Empty(key, GetPack(key));

    internal static AssetPackInfo? GetPack(string key) =>
        Packs.Value.TryGetValue(key, out var pack) ? pack : null;

    private static IReadOnlyDictionary<string, AssetBundle> Load()
    {
        var assembly = typeof(BundledManifest).Assembly;
        var manifest = new EmbeddedAssetPayloadSource(assembly).Read(AssetManifest.ManifestResourceName);
        return AssetManifest.Parse(manifest, Packs.Value);
    }

    private static IReadOnlyDictionary<string, AssetPackInfo> LoadPacks()
    {
        var assembly = typeof(BundledManifest).Assembly;
        var manifest = new EmbeddedAssetPayloadSource(assembly).Read(AssetPackManifest.ManifestResourceName);
        return AssetPackManifest.Parse(manifest);
    }
}