namespace Tobira.Core.Tests;

public sealed class SettingsTransferTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tobira-tests", Guid.NewGuid().ToString("N"));

    private string PathA => Path.Combine(_folder, "a.json");

    private string PathB => Path.Combine(_folder, "b.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Exported_settings_arrive_on_another_install()
    {
        var source = new AppSettings(PathA);
        source.Theme = "dark";
        source.Put("popup.selColor", "FF8800");
        source.Put("popupSubsOnly", "on");

        var target = new AppSettings(PathB);
        var applied = target.Import(source.Export());

        Assert.Equal(3, applied);
        Assert.Equal("dark", target.Theme);
        Assert.Equal("FF8800", target.Text("popup.selColor"));
        Assert.Equal("on", target.Text("popupSubsOnly"));
    }

    [Fact]
    public void The_download_folder_stays_with_the_pc()
    {
        var source = new AppSettings(PathA);
        source.DownloadFolder = @"D:\elsewhere";
        source.Theme = "light";
        Assert.DoesNotContain("elsewhere", source.Export());

        var target = new AppSettings(PathB);
        target.DownloadFolder = @"C:\mine";
        target.Import(source.Export());

        Assert.Equal(@"C:\mine", target.DownloadFolder);
        Assert.Equal("light", target.Theme);
    }

    [Fact]
    public void Importing_replaces_what_the_file_does_not_mention()
    {
        var source = new AppSettings(PathA);
        source.Theme = "dark";

        var target = new AppSettings(PathB);
        target.Put("popupViz", "on");
        target.Import(source.Export());

        Assert.Equal(string.Empty, target.Text("popupViz"));
        Assert.Equal("dark", target.Theme);
    }

    [Fact]
    public void Import_raises_one_change_and_rejects_other_files()
    {
        var settings = new AppSettings(PathA);
        settings.Theme = "dark";
        var changes = 0;
        settings.Changed += (_, _) => changes++;

        Assert.Throws<FormatException>(() => settings.Import("""{ "theme": "light" }"""));
        Assert.Throws<FormatException>(() => settings.Import("not json"));
        Assert.Throws<FormatException>(() => settings.Import("""{ "app": "Tobira settings", "version": 99, "settings": {} }"""));
        Assert.Equal("dark", settings.Theme);
        Assert.Equal(0, changes);
        Assert.False(SettingsTransfer.IsExport("not json"));
        Assert.True(SettingsTransfer.IsExport(settings.Export()));

        settings.Import(new AppSettings(PathB).Export());
        Assert.Equal(1, changes);
    }
}