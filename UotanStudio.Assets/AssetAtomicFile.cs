namespace UotanStudio.Assets;

internal static class AssetAtomicFile
{
    internal static void Publish(string stagedPath, string targetPath)
    {
        try
        {
            File.Move(stagedPath, targetPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(stagedPath))
                {
                    File.Delete(stagedPath);
                }
            }
            catch
            {
            }

            throw;
        }
    }

    internal static void Write(string path, ReadOnlySpan<byte> bytes)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new InvalidOperationException($"The path '{path}' has no parent directory. 路径 '{path}' 没有父目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporaryPath, bytes);
            Publish(temporaryPath, path);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}