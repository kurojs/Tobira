using System.Net;
using System.Text;
using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests.Transcripts;

public sealed class CloudTranscriberTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gemini").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Fake : HttpMessageHandler
    {
        public List<string> Calls { get; } = new();

        public bool Fail { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Calls.Add($"{request.Method} {url}");
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            var body = "{}";
            if (url.EndsWith("/upload/v1beta/files"))
            {
                response.Headers.Add("X-Goog-Upload-URL", "https://upload.test/session");
            }
            else if (url.StartsWith("https://upload.test"))
            {
                body = """{"file":{"name":"files/a","uri":"https://files.test/a","state":"ACTIVE"}}""";
            }
            else if (url.EndsWith("/v1beta/interactions"))
            {
                if (Fail)
                {
                    response.StatusCode = HttpStatusCode.TooManyRequests;
                    body = """{"error":{"message":"quota"}}""";
                }
                else
                {
                    Assert.Contains("timestamp_granularities", await request.Content!.ReadAsStringAsync(cancellationToken));
                    body = """{"steps":[{"content":[{"type":"text","text":"Hello world.","annotations":[{"type":"word_info","text":"Hello","start_offset":"0.100s","end_offset":"0.400s"},{"type":"word_info","text":"world.","start_offset":"0.500s","end_offset":"0.800s"}]}]}]}""";
                }
            }
            else if (url.EndsWith(":generateContent"))
            {
                body = """{"candidates":[{"content":{"parts":[{"text":"[{\"start\":\"00:01.5\",\"end\":\"01:02\",\"text\":\"Hola\"}]"}]}}]}""";
            }

            response.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return response;
        }
    }

    private string Audio()
    {
        var path = Path.Combine(_folder, "a.mp3");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }

    [Fact]
    public async Task DedicatedModelBuildsLinesFromWordsAndDeletesTheUpload()
    {
        var fake = new Fake();
        var srt = await CloudTranscriber.TranscribeAsync(new HttpClient(fake), "k", TranscriptionModels.Default, Audio());

        var cue = Assert.Single(SubtitleParser.Parse(srt, SubtitleFormat.Srt));
        Assert.Equal("Hello world.", cue.Text);
        Assert.Equal(TimeSpan.FromMilliseconds(100), cue.Start);
        Assert.Contains(fake.Calls, c => c.StartsWith("DELETE") && c.EndsWith("files/a"));
    }

    [Fact]
    public async Task GeneralModelReadsTimedJson()
    {
        var srt = await CloudTranscriber.TranscribeAsync(new HttpClient(new Fake()), "k", TranscriptionModels.Find("gemini-3.8-flash"), Audio());

        var cue = Assert.Single(SubtitleParser.Parse(srt, SubtitleFormat.Srt));
        Assert.Equal(TimeSpan.FromSeconds(62), cue.End);
    }

    [Fact]
    public async Task QuotaIsReportedAsSuch()
    {
        var error = await Assert.ThrowsAsync<CloudTranscriptionException>(() =>
            CloudTranscriber.TranscribeAsync(new HttpClient(new Fake { Fail = true }), "k", TranscriptionModels.Default, Audio()));

        Assert.Equal(TranscriptionError.Quota, error.Kind);
    }

    [Fact]
    public void Mp3IsCutOnFramesWithRealOffsets()
    {
        // MPEG-1 layer III, 128 kbps, 44.1 kHz: 417 bytes and 26.12 ms per frame.
        var audio = new byte[417 * 100];
        for (var i = 0; i < audio.Length; i += 417)
        {
            audio[i] = 0xFF;
            audio[i + 1] = 0xFB;
            audio[i + 2] = 0x90;
        }

        var segments = Mp3Splitter.Split(audio, 1.0);

        Assert.Equal(3, segments.Count);
        Assert.Equal(417 * 38, segments[1].Start);
        Assert.Equal(38 * 1152 / 44100.0, segments[1].OffsetSeconds, 6);
        Assert.Equal(audio.Length, segments.Sum(s => s.Length));
    }

    [Fact]
    public void JapaneseWordsJoinWithoutSpaces()
    {
        var words = new[] { "\u6295", "\u8CC7", "\u3067\u3059", "\u3002", "\u682A" }
            .Select((w, i) => new TimedWord(TimeSpan.FromSeconds(i * 0.2), TimeSpan.FromSeconds((i * 0.2) + 0.2), w))
            .ToList();

        var cues = WordLines.Build(words);

        Assert.Equal(["\u6295\u8CC7\u3067\u3059\u3002", "\u682A"], cues.Select(c => c.Text));
    }
}
