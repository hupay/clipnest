using System.IO;
using ClipNest.App.Services;
using ClipNest.Storage;
using Path = System.IO.Path;

namespace ClipNest.SmokeTests;

public sealed class AppSettingsStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTrips()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestSettingsTests", Guid.NewGuid().ToString("N"));

        try
        {
            var paths = new StoragePaths(root);
            var store = new AppSettingsStore(paths);

            var defaults = store.Load();
            Assert.True(defaults.AutoStart);
            Assert.False(defaults.RealtimeCapture);

            defaults.AutoStart = false;
            defaults.RealtimeCapture = true;
            store.Save(defaults);

            var reloaded = store.Load();
            Assert.False(reloaded.AutoStart);
            Assert.True(reloaded.RealtimeCapture);
            Assert.True(File.Exists(Path.Combine(paths.Root, "config.json")));
        }
        finally
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch
            {
                // 清理失败不影响测试结论
            }
        }
    }
}
