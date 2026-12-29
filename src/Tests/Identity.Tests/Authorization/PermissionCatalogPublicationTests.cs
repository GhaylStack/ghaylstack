using System.Reflection;
using System.Runtime.Loader;
using GhaylStack.Framework.Shared.Constants;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class PermissionCatalogPublicationTests
{
    [Fact]
    public void ReadersSeeWholeBatchesAndStableSnapshots()
    {
        // Synthetic permissions must never enter the process-wide catalog used by other tests.
        var isolated = new AssemblyLoadContext("Permission catalog test", isCollectible: true);
        try
        {
            var shared = typeof(PermissionConstants).Assembly;
            var tests = typeof(PermissionCatalogPublicationTests).Assembly;
            isolated.LoadFromAssemblyPath(shared.Location);
            var type = isolated.LoadFromAssemblyPath(tests.Location)
                .GetType(typeof(PermissionCatalogPublicationTests).FullName!, throwOnError: true)!;
            Assert.NotSame(tests, type.Assembly);
            var exercise = type.GetMethod(nameof(ExerciseCatalog), BindingFlags.NonPublic | BindingFlags.Static)!;
            exercise.CreateDelegate<Action>()();
        }
        finally
        {
            isolated.Unload();
        }
    }

    private static void ExerciseCatalog()
    {
        var empty = PermissionConstants.All;
        Assert.Empty(empty);
        Assert.Throws<ArgumentNullException>(() => PermissionConstants.Register(null!));
        var read = new GhaylPermission("Read", "Read", "Documents.Folder", IsBasic: true);
        var root = new GhaylPermission("Archive", "Archive", "Documents.Folder", IsRoot: true);
        var distinctCase = read with { Action = "read", IsBasic = false };
        PermissionConstants.Register([read, read with { IsRoot = true }, root, distinctCase]);
        var snapshot = PermissionConstants.All;

        Assert.Equal("Permissions.Documents.Folder.Read", read.Name);
        Assert.Equal([read, root, distinctCase], snapshot);
        Assert.Equal([read, distinctCase], PermissionConstants.Admin);
        Assert.Equal(root, Assert.Single(PermissionConstants.Root));
        Assert.Equal(read, Assert.Single(PermissionConstants.Basic));
        Assert.Empty(empty);
        var mutable = Assert.IsAssignableFrom<IList<GhaylPermission>>(snapshot);
        Assert.Throws<NotSupportedException>(() => mutable.Clear());
        PermissionConstants.Register([read, root]);
        Assert.Same(snapshot, PermissionConstants.All);

        const int writers = 24;
        Parallel.For(0, writers, index =>
        {
            var resource = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Batch.{index}");
            var first = new GhaylPermission("View", "View", resource);
            var second = new GhaylPermission("Write", "Write", resource);
            PermissionConstants.Register([first, first, second, root]);
            var published = PermissionConstants.All;
            Assert.Equal(0, (published.Count - snapshot.Count) % 2);
            for (int i = snapshot.Count; i < published.Count; i += 2)
            {
                Assert.Equal(published[i].Resource, published[i + 1].Resource);
            }
        });

        Assert.Equal(3, snapshot.Count);
        Assert.Equal(3 + 2 * writers, PermissionConstants.All.Count);
    }
}
