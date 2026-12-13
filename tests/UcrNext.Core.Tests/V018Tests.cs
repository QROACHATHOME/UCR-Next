namespace UcrNext.Core.Tests;

/// <summary>v0.18: Simple / Advanced mode is a saved setting; Simple is the default.</summary>
public class SimpleModeTests
{
    [Fact]
    public void Simple_is_the_default_and_advanced_is_remembered()
    {
        Assert.False(new AppSettings().AdvancedMode);
        var path = Path.Combine(Path.GetTempPath(), "ucrnext-test-" + Guid.NewGuid() + ".json");
        try
        {
            new AppSettings { AdvancedMode = true }.Save(path);
            Assert.True(AppSettings.Load(path).AdvancedMode);
            File.WriteAllText(path, """{ "Theme": "Dark" }"""); // settings from an older version
            Assert.False(AppSettings.Load(path).AdvancedMode);
        }
        finally { File.Delete(path); }
    }
}
