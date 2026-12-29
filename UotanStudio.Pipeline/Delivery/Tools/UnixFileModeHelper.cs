namespace UotanStudio.Pipeline.Delivery;

internal static class DeliveryUnixPermissions
{
    /// <summary>
    /// Applies user/group/other read-execute permissions (plus user write) to <paramref name="path"/> on
    /// Unix platforms; on Windows it returns without touching the file.
    /// <para>在 Unix 平台上为 <paramref name="path"/> 应用用户/组/其他的读执行权限（外加用户写权限）；
    /// Windows 上直接返回，不改动文件。</para>
    /// </summary>
    /// <param name="path">Absolute path of the delivered file. <para>交付文件的绝对路径。</para></param>
    internal static void SetExecutable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }
}