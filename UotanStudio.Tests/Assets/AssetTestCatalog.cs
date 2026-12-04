using System.Text;
using System.Text.Json;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Tests.Assets;

internal sealed record AssetTestFile(string Bundle, string Path, long Length, string Sha256, string FrameSha256,
    string FramePath, string Origin = "source");

internal static class AssetTestCatalog
{
    internal static string Digest(string seed) => Sha256.ComputeHexLower(Encoding.UTF8.GetBytes(seed));

    internal static string Build(int schemaVersion, string sourceVersion, int sourceRevision, params AssetTestFile[] files)
    {
        var builder = new StringBuilder();
        builder.Append("{\"schemaVersion\":").Append(schemaVersion)
            .Append(",\"sourceVersion\":\"").Append(EncodeJson(sourceVersion))
            .Append("\",\"sourceRevision\":").Append(sourceRevision)
            .Append(",\"sourceCommit\":\"pending\",\"bundles\":[");
        var firstBundle = true;
        foreach (var group in files.GroupBy(static file => file.Bundle, StringComparer.Ordinal))
        {
            if (!firstBundle)
            {
                builder.Append(',');
            }

            firstBundle = false;
            builder.Append("{\"bundle\":\"").Append(EncodeJson(group.Key)).Append("\",\"files\":[");
            var firstFile = true;
            foreach (var file in group)
            {
                if (!firstFile)
                {
                    builder.Append(',');
                }

                firstFile = false;
                builder.Append("{\"path\":\"").Append(EncodeJson(file.Path))
                    .Append("\",\"framePath\":\"").Append(EncodeJson(file.FramePath))
                    .Append("\",\"encoding\":\"zstd\",\"origin\":\"").Append(EncodeJson(file.Origin))
                    .Append("\",\"uncompressedLength\":").Append(file.Length)
                    .Append(",\"sha256\":\"").Append(file.Sha256)
                    .Append("\",\"frameSha256\":\"").Append(file.FrameSha256)
                    .Append("\",\"license\":\"test\"}");
            }

            builder.Append("]}");
        }

        builder.Append("]}");
        return builder.ToString();
    }

    private static string EncodeJson(string value) => JsonEncodedText.Encode(value).ToString();
}