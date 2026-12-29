namespace UotanStudio.Services.FileManagement;

internal enum ImageBrowserEntryKind
{
    File,
    Directory,
    Symlink,
}

internal sealed record ImageBrowserEntry(string Path, long Size, ImageBrowserEntryKind Kind);