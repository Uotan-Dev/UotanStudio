using UotanStudio.Paths;
using Xunit;

namespace UotanStudio.Tests.Architecture;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PathRootsCollection
{
    public const string Name = "Path roots";
}

[Collection(PathRootsCollection.Name)]
public class PathRootsTests
{
    [Fact]
    public void Current_WithNothingPublished_ReturnsPlatformDefaults()
    {
        var previous = PathRoots.Current;
        try
        {
            PathRoots.Register(null);

            Assert.Same(PlatformPathRoots.Instance, PathRoots.Current);
            Assert.Equal(PlatformPathRoots.Instance.Root, PathRoots.Root);
            Assert.Equal(PlatformPathRoots.Instance.DefaultProjectsRoot, PathRoots.DefaultProjectsRoot);
        }
        finally
        {
            PathRoots.Register(previous);
        }
    }

    [Fact]
    public void Register_PublishedRoots_OverridePlatformDefaults()
    {
        var previous = PathRoots.Current;
        var staged = new StagedRoots();
        try
        {
            PathRoots.Register(staged);

            Assert.Same(staged, PathRoots.Current);
            Assert.Equal(staged.Root, PathRoots.Root);
            Assert.Equal(staged.DefaultProjectsRoot, PathRoots.DefaultProjectsRoot);
        }
        finally
        {
            PathRoots.Register(previous);
        }
    }

    [Fact]
    public void Root_AfterRepublishing_ObservesTheNewAnswerWithoutRestart()
    {
        var previous = PathRoots.Current;
        try
        {
            var first = new StagedRoots();
            var second = new StagedRoots();

            PathRoots.Register(first);
            var seenByFirstConsumer = PathRoots.Root;

            PathRoots.Register(second);
            var seenBySameConsumer = PathRoots.Root;

            Assert.Equal(first.Root, seenByFirstConsumer);
            Assert.Equal(second.Root, seenBySameConsumer);
            Assert.NotEqual(seenByFirstConsumer, seenBySameConsumer);
        }
        finally
        {
            PathRoots.Register(previous);
        }
    }

    [Fact]
    public void TempRoot_WithPublishedDirectoryThatDoesNotExist_CreatesIt()
    {
        var previous = PathRoots.Current;
        var owner = Path.Combine(Path.GetTempPath(), "uotan-pathroots-" + Guid.NewGuid().ToString("N"));
        var directory = Path.Combine(owner, "scratch");
        try
        {
            Assert.False(Directory.Exists(directory));
            PathRoots.Register(new StagedRoots { TempRootOverride = directory });

            var resolved = PathRoots.TempRoot;

            Assert.Equal(directory, resolved);
            Assert.True(Directory.Exists(directory),
                "consumers open scratch paths with a create-new mode, so the root must exist before use");
        }
        finally
        {
            PathRoots.Register(previous);
            DeleteCreatedDirectory(directory);
            DeleteOwnedDirectory(owner);
        }
    }

    private static void DeleteCreatedDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteOwnedDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class StagedRoots : IPathRoots
    {
        private readonly string _id = Guid.NewGuid().ToString("N");

        public string Root => Path.Combine(Path.GetTempPath(), "uotan-roots-" + _id, "data");

        public string DefaultProjectsRoot => Path.Combine(Path.GetTempPath(), "uotan-roots-" + _id, "projects");

        public string TempRootOverride { get; init; } = string.Empty;

        public string TempRoot => string.IsNullOrEmpty(TempRootOverride)
            ? Path.Combine(Path.GetTempPath(), "uotan-roots-" + _id, "temp")
            : TempRootOverride;
    }
}