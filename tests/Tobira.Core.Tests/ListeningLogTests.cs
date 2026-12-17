using Tobira.Core.Study;

namespace Tobira.Core.Tests;

public class ListeningLogTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "tobira-log-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void Time_accumulates_per_day_and_survives_reopening()
    {
        var path = TempFile();
        var today = new DateOnly(2026, 3, 10);
        try
        {
            var log = new ListeningLog(path);
            log.Add(today, 60);
            log.Add(today, 30.5);
            log.Add(today.AddDays(-1), 100);
            log.Add(today.AddDays(-30), 999);

            var reopened = new ListeningLog(path);
            Assert.Equal(90.5, reopened.SecondsOn(today));
            Assert.Equal(190.5, reopened.SecondsInLastDays(today, 7));
            Assert.Equal(2, reopened.Streak(today));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Invalid_amounts_are_ignored_and_a_damaged_file_means_no_history()
    {
        var path = TempFile();
        var today = new DateOnly(2026, 3, 10);
        try
        {
            File.WriteAllText(path, "{ not json");
            var log = new ListeningLog(path);
            log.Add(today, 0);
            log.Add(today, -5);
            log.Add(today, double.NaN);

            Assert.Equal(0, log.SecondsOn(today));
            Assert.Equal(0, log.Streak(today));
            log.Add(today, 5);
            Assert.Equal(5, new ListeningLog(path).SecondsOn(today));
        }
        finally
        {
            File.Delete(path);
        }
    }
}