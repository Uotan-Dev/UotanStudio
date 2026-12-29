using UotanStudio.Paths;

namespace UotanStudio.Compress.Shared.IO;

internal static class ScratchFile
{
    /// <summary>Builds a unique scratch path under the published scratch root with the given prefix and extension.
    /// <para>在公布的刮擦根目录下按给定前缀与扩展名构造唯一的刮擦路径。</para></summary>
    /// <param name="prefix">File-name prefix placed before the GUID; an empty value leaves a name that starts with the separating dash.
    /// <para>置于 GUID 之前的文件名前缀；为空时名称以分隔短横线开头。</para></param>
    /// <param name="extension">File-name suffix appended after the GUID, for example <c>.tmp</c>.
    /// <para>追加在 GUID 之后的文件名后缀，例如 <c>.tmp</c>。</para></param>
    /// <returns>A path inside the scratch root built from <paramref name="prefix"/>, a fresh GUID and <paramref name="extension"/>; no file is created.
    /// <para>刮擦根目录内由 <paramref name="prefix"/>、新 GUID 与 <paramref name="extension"/> 组成的路径，不会创建文件。</para></returns>
    public static string CreateScratchPath(string prefix, string extension = ".tmp")
        => Path.Combine(PathRoots.TempRoot, $"{prefix}-{Guid.NewGuid():N}{extension}");
}