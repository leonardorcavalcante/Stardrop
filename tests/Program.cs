using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using SharpCompress.Archives;
using Stardrop.Utilities.External;
using Stardrop.Utilities.Internal;

string folder = Directory.CreateTempSubdirectory().FullName;
try
{
    string link = $"nxm://stardewvalley/mods/1/files/2?expires={DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}&key=test-only";
    int requests = 0;
    var status = HttpStatusCode.OK;
    using var api = new HttpClient(new Handler(request =>
    {
        Assert(request.Headers.Contains("apikey"), "API credentials missing");
        Assert(request.RequestUri!.AbsolutePath.EndsWith("/1/files/2/download_link.json"), "Wrong file");
        if (++requests == 1)
        {
            var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            return limited;
        }
        return new HttpResponseMessage(status) { Content = new StringContent("""[{"URI":"https://cdn.example.test/file"}]""") };
    })) { BaseAddress = new Uri("https://api.example.test/") };
    api.DefaultRequestHeaders.Add("apikey", "test-only");
    using var cdn = new HttpClient(new Handler(r =>
    {
        Assert(!r.Headers.Contains("apikey"), "Credential sent to CDN");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[200_000]) };
    }));
    var downloader = new FreeDownloadProvider(api, cdn);
    using (var target = File.Create(Path.Combine(folder, "download")))
    {
        long last = 0;
        await downloader.DownloadAsync(link, target, (count, _) => last = count, default);
        Assert(requests == 2 && last == 200_000 && target.Length == last, "Stream or retry failed");
    }
    await Throws<UnauthorizedAccessException>(() => downloader.DownloadAsync(link.Split('?')[0], Stream.Null, (_,_) => {}, default));
    await Throws<UnauthorizedAccessException>(() => downloader.DownloadAsync(link.Split('?')[0] + "?key=test&expires=1", Stream.Null, (_,_) => {}, default));
    Assert(requests == 2, "Invalid authorization triggered a request");
    status = HttpStatusCode.Unauthorized;
    await Throws<UnauthorizedAccessException>(() => downloader.DownloadAsync(link, Stream.Null, (_,_) => {}, default));
    Assert(!FreeDownloadProvider.Identify(link.Replace("stardewvalley","othergame"), out _, out _), "Wrong game accepted");

    string mod = Directory.CreateDirectory(Path.Combine(folder, "mod")).FullName;
    string config = Path.Combine(mod, "config.json");
    File.WriteAllText(config, "user settings");
    File.WriteAllText(Path.Combine(mod, "version"), "old");
    var backup = new UpdateBackup(Path.Combine(folder, "backups"));
    backup.Capture(mod);
    Directory.Delete(mod, true);
    Directory.CreateDirectory(mod);
    File.WriteAllText(config, "default settings");
    backup.PreserveConfigs();
    Assert(File.ReadAllText(config) == "user settings", "Configuration lost");
    try
    {
        File.WriteAllText(Path.Combine(mod, "partial"), "new data");
        throw new IOException("Installation interrupted");
    }
    catch (IOException) { backup.Rollback(); }
    Assert(File.ReadAllText(Path.Combine(mod, "version")) == "old" && !File.Exists(Path.Combine(mod, "partial")), "Rollback failed");

    string archive = Path.Combine(folder, "mod.zip");
    using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) zip.CreateEntry("../outside");
    using (var reader = ArchiveFactory.OpenArchive(archive))
        await Throws<InvalidDataException>(() => { UpdateBackup.Validate(reader); return Task.CompletedTask; });
    status = HttpStatusCode.OK;
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    await Throws<OperationCanceledException>(() => downloader.DownloadAsync(link, Stream.Null, (_,_) => {}, cancelled.Token));

    int remoteCalls = 0;
    using var guarded = new HttpClient(new NexusApiHandler(new Handler(_ =>
    {
        remoteCalls++;
        return new HttpResponseMessage(HttpStatusCode.OK);
    })));
    await Throws<HttpRequestException>(() => guarded.GetAsync("https://cdn.example.test/file"));
    using var accepted = await guarded.GetAsync("https://api.nexusmods.com/v1/users/validate.json");
    Assert(remoteCalls == 1, "Credential origin guard failed");
    Console.WriteLine("Passed download, rate limit, credential isolation, authorization, archive validation, config and rollback checks.");
}
finally { Directory.Delete(folder, true); }

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static async Task Throws<T>(Func<Task> operation) where T : Exception
{
    try { await operation(); } catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(send(request));
}
