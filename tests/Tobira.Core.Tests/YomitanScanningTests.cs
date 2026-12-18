using Tobira.Core.Study;

namespace Tobira.Core.Tests;

public class YomitanScanningTests
{
    private static YomitanScanning With(string inputs, bool enable = true) => YomitanScanning.Parse("""
        {"profileCurrent":1,"profiles":[
          {"options":{"general":{},"scanning":{"inputs":[]}}},
          {"options":{"general":{"enable":ENABLE,"popupWidth":500,"popupHeight":300},
                      "scanning":{"delay":150,"length":20,"inputs":[INPUTS]}}}]}
        """.Replace("ENABLE", enable ? "true" : "false").Replace("INPUTS", inputs));

    private static HashSet<string> Held(params string[] keys) => [.. keys];

    [Fact]
    public void ReadsTheCurrentProfile()
    {
        var options = With("""{"include":"alt","exclude":"","types":{"mouse":true}}""");
        Assert.Equal(500, options.PopupWidth);
        Assert.Equal(300, options.PopupHeight);
        Assert.Equal(20, options.Length);
        Assert.True(options.TryMatch(Held("alt"), out _));
        Assert.False(options.TryMatch(Held("shift"), out _));
    }

    [Fact]
    public void NoModifierScansAfterTheConfiguredDelay()
    {
        var options = With("""{"include":"","exclude":"mouse0","types":{"mouse":true}}""");
        Assert.True(options.TryMatch(Held(), out var delay));
        Assert.Equal(150, delay);
        Assert.False(options.TryMatch(Held("mouse0"), out _));
    }

    [Fact]
    public void ModifierInputWinsWithoutDelay()
    {
        var options = With("""{"include":"","exclude":""},{"include":"ctrl, shift","exclude":""}""");
        Assert.True(options.TryMatch(Held("ctrl", "shift"), out var delay));
        Assert.Equal(0, delay);
    }

    [Fact]
    public void TouchOnlyInputsAreIgnored() =>
        Assert.False(With("""{"include":"","exclude":"","types":{"mouse":false,"touch":true}}""").TryMatch(Held(), out _));

    [Fact]
    public void DisabledYomitanNeverScans() =>
        Assert.False(With("""{"include":"shift","exclude":""}""", enable: false).TryMatch(Held("shift"), out _));
}
