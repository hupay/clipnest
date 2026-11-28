using ClipNest.App.Services;
using Microsoft.Win32;

namespace ClipNest.SmokeTests;

public sealed class StartupRegistrationTests
{
    [Fact]
    public void Enable_Disable_WritesAndRemovesRunValue()
    {
        if (!OperatingSystem.IsWindows()) return;

        // 使用独立的临时注册表键，不触碰真实的 Run 项
        var keyPath = $@"Software\ClipNest.Tests\{Guid.NewGuid():N}";
        var registration = new StartupRegistration(keyPath, "ClipNestTest");

        try
        {
            Assert.False(registration.IsEnabled);

            Assert.True(registration.SetEnabled(true, @"C:\Apps\ClipNest.exe"));
            Assert.True(registration.IsEnabled);
            Assert.Equal("\"C:\\Apps\\ClipNest.exe\" --minimized", registration.GetRegisteredCommand());

            Assert.True(registration.SetEnabled(false));
            Assert.False(registration.IsEnabled);
        }
        finally
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }
            catch
            {
                // 清理失败不影响测试结论
            }
        }
    }
}
