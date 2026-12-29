using UotanStudio.Assets;
using UotanStudio.Core.Magic.Generated;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Core.Magic;

internal static class CompiledMagicRules
{
    private static readonly Lazy<byte[]> Decoded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static byte[] Rules => Decoded.Value;

    private static byte[] Load()
    {
        var rules = AssetStore.Read(AssetCatalog.MagicRules, AssetNames.Magic.Rules);
        if (rules.Length != CompiledMagicData.RulesByteLength)
        {
            throw new InvalidDataException(
                $"The compiled magic rule table '{AssetNames.Magic.Rules}' is {rules.Length} bytes while the generator recorded {CompiledMagicData.RulesByteLength}. "
                + $"编译型魔数规则表 '{AssetNames.Magic.Rules}' 为 {rules.Length} 字节，与生成器记录的 {CompiledMagicData.RulesByteLength} 字节不符。");
        }

        var digest = Sha256.ComputeHexLower(rules);
        if (!string.Equals(digest, CompiledMagicData.RulesSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"The compiled magic rule table '{AssetNames.Magic.Rules}' hashes to {digest} instead of {CompiledMagicData.RulesSha256}. "
                + $"编译型魔数规则表 '{AssetNames.Magic.Rules}' 摘要为 {digest}，与生成器记录的 {CompiledMagicData.RulesSha256} 不符。");
        }

        return rules;
    }
}