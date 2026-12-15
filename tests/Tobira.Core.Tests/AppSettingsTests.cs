namespace Tobira.Core.Tests;

public sealed class AppSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "tobira-tests", Guid.NewGuid().ToString("N"), "s.json");

    public void Dispose()
    {
        if (Directory.Exists(Path.GetDirectoryName(_path)))
        {
            Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
        }
    }

    [Fact]
    public void Defaults_without_a_file()
    {
        var settings = new AppSettings(_path);

        Assert.Equal(1.0, settings.Speed);
        Assert.Equal(15, settings.SkipSeconds);
        Assert.Equal("system", settings.Theme);
        Assert.Equal("mica", settings.Backdrop);
        Assert.False(settings.AutoDownload);
        Assert.Equal(100, settings.UiScale);
        Assert.Equal(AppSettings.DefaultBackdropOpacity, settings.BackdropOpacity);
    }

    [Fact]
    public void Scale_and_opacity_are_validated_and_remembered()
    {
        var settings = new AppSettings(_path);
        settings.UiScale = 125;
        settings.Backdrop = "transparent";
        settings.BackdropOpacity = 250;

        var reopened = new AppSettings(_path);
        Assert.Equal(125, reopened.UiScale);
        Assert.Equal("transparent", reopened.Backdrop);
        Assert.Equal(100, reopened.BackdropOpacity);

        reopened.BackdropOpacity = -5;
        reopened.UiScale = 137; // not an offered choice: falls back to the default
        Assert.Equal(0, reopened.BackdropOpacity);
        Assert.Equal(100, reopened.UiScale);
    }

    [Fact]
    public void Values_survive_a_restart()
    {
        var settings = new AppSettings(_path);
        settings.Speed = 1.5;
        settings.SkipSeconds = 30;
        settings.Backdrop = "acrylic";
        settings.AutoDownload = true;

        var reopened = new AppSettings(_path);

        Assert.Equal(1.5, reopened.Speed);
        Assert.Equal(30, reopened.SkipSeconds);
        Assert.Equal("acrylic", reopened.Backdrop);
        Assert.True(reopened.AutoDownload);
    }
}
