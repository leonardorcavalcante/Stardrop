using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace Stardrop.Utilities.External;

internal sealed class FreeDownloadProvider
{
    private readonly HttpClient api;
    private readonly HttpClient cdn;

    internal FreeDownloadProvider(HttpClient api, HttpClient cdn)
    {
        this.api = api;
        this.cdn = cdn;
    }

    internal static bool Identify(string? link, out int mod, out int file)
    {
        mod = file = 0;
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "nxm" ||
            uri.Host != "stardewvalley" || uri.UserInfo.Length != 0) return false;
        var parts = uri.AbsolutePath.Split('/');
        return parts.Length == 5 && parts[1] == "mods" && parts[3] == "files" &&
            int.TryParse(parts[2], out mod) && mod > 0 && int.TryParse(parts[4], out file) && file > 0;
    }

    private sealed record Mirror([property: JsonPropertyName("URI")] string Uri);

    internal async Task<string> ResolveAsync(string link, CancellationToken token)
    {
        if (!Identify(link, out var mod, out var file)) throw new InvalidDataException("Invalid Stardew Valley link.");
        var query = HttpUtility.ParseQueryString(new Uri(link).Query);
        string? key = query["key"];
        if (string.IsNullOrWhiteSpace(key) || !long.TryParse(query["expires"], out long expiry) ||
            expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new UnauthorizedAccessException("Authorize this file again on Nexus Mods.");

        string endpoint = $"games/stardewvalley/mods/{mod}/files/{file}/download_link.json?key={Uri.EscapeDataString(key)}&expires={expiry}";
        using var authorization = await GetAsync(api, endpoint, token);
        var mirrors = await authorization.Content.ReadFromJsonAsync<Mirror[]>(cancellationToken: token);
        var address = mirrors?.Select(m => m.Uri).FirstOrDefault(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == "https");
        if (address == null) throw new InvalidDataException("Nexus returned no download server.");
        return address;
    }

    internal async Task DownloadAsync(string link, Stream output, Action<long,long?> progress, CancellationToken token)
    {
        long initial = output.CanSeek ? output.Position : 0;
        for (int attempt = 0; ; attempt++)
        {
            var address = await ResolveAsync(link, token);
            try
            {
                await CopyAsync(address, output, progress, token);
                return;
            }
            catch (Exception error) when (attempt < 2 && output.CanSeek &&
                error is HttpRequestException or UnauthorizedAccessException or EndOfStreamException)
            {
                output.SetLength(initial);
                output.Position = initial;
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token);
            }
        }
    }

    private async Task CopyAsync(string address, Stream output, Action<long,long?> progress, CancellationToken token)
    {
        using var response = await GetAsync(cdn, address, token);
        using var source = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[81920];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, token)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            total += count;
            progress(total, response.Content.Headers.ContentLength);
        }
        if (response.Content.Headers.ContentLength is long length && total != length)
            throw new EndOfStreamException("Incomplete download.");
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string uri, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            HttpResponseMessage result;
            try { result = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token); }
            catch (HttpRequestException) when (attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token);
                continue;
            }
            if (result.IsSuccessStatusCode) return result;
            using (result)
            {
                if (result.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                    throw new UnauthorizedAccessException("Nexus rejected the credentials or file authorization.");
                int status = (int)result.StatusCode;
                if (attempt >= 2 || (status != 429 && status < 500))
                    throw new IOException($"Download server returned HTTP {status}.");
                var delay = result.Headers.RetryAfter?.Delta ??
                    (result.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(status == 429 ? 60 : 1 << attempt);
                if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            }
        }
    }
}
