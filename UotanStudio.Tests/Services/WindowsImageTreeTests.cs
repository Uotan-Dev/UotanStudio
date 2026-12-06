using System.Runtime.CompilerServices;
using UotanStudio.Services.WindowsImage;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.WindowsImage.Iso;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class WindowsImageTreeTests
{
    private static WindowsImageTreeEntry File(string path, long length = 16)
        => new(WindowsImageTreePath.Normalize(path), WindowsImageTreePath.GetName(path), false, length);

    private static WindowsImageTreeEntry Directory(string path)
        => new(WindowsImageTreePath.Normalize(path), WindowsImageTreePath.GetName(path), true, 0);

    private static WindowsImageTreeViewModel CreateViewModel(
        Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>> entries)
    {
        var source = new FakeSource(entries);
        return new WindowsImageTreeViewModel((_, _) => Task.FromResult<IWindowsImageTreeSource>(source), false);
    }

    [Fact]
    public async Task LoadAsync_FakeSource_BuildsSortedRootAndFirstLevel()
    {
        var entries = new Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>>
        {
            ["/"] = [File("/zzz.txt"), Directory("/EFI"), Directory("/Boot")]
        };
        var model = CreateViewModel(entries);
        try
        {
            await model.LoadAsync("C:/images/esp.img", TestContext.Current.CancellationToken);

            Assert.Single(model.Roots);
            Assert.Equal("esp.img", model.Roots[0].Name);
            Assert.Equal("/", model.Roots[0].Path);
            Assert.Equal(new[] { "Boot", "EFI", "zzz.txt" },
                model.Roots[0].Children.Select(static node => node.Name));
            Assert.Equal(4, model.LoadedEntryCount);
            Assert.Null(model.ErrorMessageKey);
            Assert.False(model.IsLoading);
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task ExpandAsync_Directory_LoadsChildrenOnlyOnce()
    {
        var entries = new Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>>
        {
            ["/"] = [Directory("/EFI")],
            ["/EFI"] = [Directory("/EFI/Microsoft"), File("/EFI/BOOTX64.EFI")]
        };
        var model = CreateViewModel(entries);
        try
        {
            await model.LoadAsync("esp.img", TestContext.Current.CancellationToken);
            var efi = model.ResolvePath("/EFI")!;

            await model.ExpandAsync(efi, TestContext.Current.CancellationToken);
            await model.ExpandAsync(efi, TestContext.Current.CancellationToken);

            Assert.True(efi.ChildrenLoaded);
            Assert.Equal(new[] { "Microsoft", "BOOTX64.EFI" },
                efi.Children.Select(static node => node.Name));
            Assert.Equal(4, model.LoadedEntryCount);
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task ExpandAsync_IsExpandedPropertyChange_LoadsChildren()
    {
        var entries = new Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>>
        {
            ["/"] = [Directory("/EFI")],
            ["/EFI"] = [File("/EFI/BOOTX64.EFI")]
        };
        var model = CreateViewModel(entries);
        try
        {
            await model.LoadAsync("esp.img", TestContext.Current.CancellationToken);
            var efi = model.ResolvePath("/EFI")!;

            efi.IsExpanded = true;
            await Task.Delay(50, TestContext.Current.CancellationToken);

            Assert.True(efi.ChildrenLoaded);
            Assert.Single(efi.Children);
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task CollapseAll_KeepsLoadedChildrenButClearsExpansion()
    {
        var entries = new Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>>
        {
            ["/"] = [Directory("/EFI")],
            ["/EFI"] = [File("/EFI/BOOTX64.EFI")]
        };
        var model = CreateViewModel(entries);
        try
        {
            await model.LoadAsync("esp.img", TestContext.Current.CancellationToken);
            var efi = model.ResolvePath("/EFI")!;
            await model.ExpandAsync(efi, TestContext.Current.CancellationToken);
            efi.IsExpanded = true;

            model.CollapseAll();

            Assert.False(efi.IsExpanded);
            Assert.True(efi.ChildrenLoaded);
            Assert.Single(efi.Children);
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task SelectAndResolvePath_ReturnsOnlyMaterializedNodes()
    {
        var entries = new Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>>
        {
            ["/"] = [Directory("/EFI")],
            ["/EFI"] = [File("/EFI/BOOTX64.EFI")]
        };
        var model = CreateViewModel(entries);
        try
        {
            await model.LoadAsync("esp.img", TestContext.Current.CancellationToken);
            var efi = model.ResolvePath("/EFI")!;
            Assert.Same(efi, model.ResolvePath("EFI"));
            await model.ExpandAsync(efi, TestContext.Current.CancellationToken);
            var file = efi.Children[0];

            model.Select(file);

            Assert.Equal("/EFI/BOOTX64.EFI", model.SelectedPath);
            Assert.Same(file, model.ResolvePath("/EFI/BOOTX64.EFI"));
            Assert.Null(model.ResolvePath("/EFI/Missing"));
            Assert.Null(model.ResolvePath("/EFI/../Boot"));
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task LoadAsync_PrecancelledToken_ReportsCancelledAndKeepsNoRoots()
    {
        var entries = new Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>>
        {
            ["/"] = [Directory("/EFI")]
        };
        var source = new FakeSource(entries);
        var model = new WindowsImageTreeViewModel((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<IWindowsImageTreeSource>(source);
        }, false);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            await model.LoadAsync("esp.img", cancellation.Token);

            Assert.Equal(WindowsImageTreeErrorKind.Cancelled, model.ErrorKind);
            Assert.Equal("WindowsImageTree_Cancelled", model.ErrorMessageKey);
            Assert.Empty(model.Roots);
            Assert.False(model.IsLoading);
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task LoadAsync_UnsupportedImage_ReportsLocalizedErrorKey()
    {
        var model = new WindowsImageTreeViewModel(
            (_, _) => throw new InvalidDataException("No supported filesystem."), false);
        try
        {
            await model.LoadAsync("unknown.img", TestContext.Current.CancellationToken);

            Assert.Equal(WindowsImageTreeErrorKind.Unsupported, model.ErrorKind);
            Assert.Equal("WindowsImageTree_Unsupported", model.ErrorMessageKey);
            Assert.True(model.HasError);
            Assert.False(string.IsNullOrWhiteSpace(model.ErrorMessage));
        }
        finally
        {
            model.Dispose();
        }
    }

    [Fact]
    public async Task EnumerateAsync_IsoSourceWithTooManyChildren_ThrowsBoundedFailure()
    {
        var children = Enumerable.Range(0, WindowsImageTreeLimits.MaxEntriesPerDirectory + 1)
            .Select(index => new WindowsImageFileEntry
            {
                Path = $"/file-{index}",
                IsDirectory = false,
                Length = 1
            })
            .ToArray();
        var source = new WindowsImageIsoTreeSource(new FakeImageFileSystem(children));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in source.EnumerateAsync("/", TestContext.Current.CancellationToken))
            {
            }
        });
        await source.DisposeAsync();
    }

    [Fact]
    public void WindowsImageTreePath_TryValidate_RejectsTraversalAndOverlongSegments()
    {
        Assert.False(WindowsImageTreePath.TryValidate("/EFI/../Boot", out _));
        Assert.False(WindowsImageTreePath.TryValidate("C:/EFI", out _));
        Assert.False(WindowsImageTreePath.TryValidate("/EFI/file\u0001", out _));
        Assert.False(WindowsImageTreePath.TryValidate("/" + new string('x', WindowsImageTreeLimits.MaxNameLength + 1), out _));
        Assert.True(WindowsImageTreePath.TryValidate("\\EFI\\BOOT\\BOOTX64.EFI", out var canonical));
        Assert.Equal("/EFI/BOOT/BOOTX64.EFI", canonical);
        Assert.Equal("/EFI/BOOT", WindowsImageTreePath.GetParent(canonical));
        Assert.Equal(3, WindowsImageTreePath.GetDepth(canonical));
    }

    private sealed class FakeImageFileSystem(
        IReadOnlyList<WindowsImageFileEntry> entries) : IWindowsImageFileSystem
    {
        public async IAsyncEnumerable<WindowsImageFileEntry> EnumerateAsync(string path = "\\",
            bool recursive = false,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return entry;
                await Task.Yield();
            }
        }

        public Stream OpenRead(string path) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeSource(
        Dictionary<string, IReadOnlyList<WindowsImageTreeEntry>> entries) : IWindowsImageTreeSource
    {
        public async IAsyncEnumerable<WindowsImageTreeEntry> EnumerateAsync(string directoryPath,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!entries.TryGetValue(WindowsImageTreePath.Normalize(directoryPath), out var children))
            {
                yield break;
            }

            foreach (var child in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return child;
                await Task.Yield();
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}