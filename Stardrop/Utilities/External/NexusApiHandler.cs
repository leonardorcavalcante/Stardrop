using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Stardrop.Utilities.External;

internal sealed class NexusApiHandler : DelegatingHandler
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private DateTimeOffset nextRequest;

    internal NexusApiHandler(HttpMessageHandler inner) : base(inner) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri is not { Scheme: "https", Host: "api.nexusmods.com", IsDefaultPort: true })
            throw new HttpRequestException("Unexpected Nexus API destination.");

        await gate.WaitAsync(token);
        try
        {
            var delay = nextRequest - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            var response = await base.SendAsync(request, token);
            var now = DateTimeOffset.UtcNow;
            nextRequest = now.AddMilliseconds(250);
            foreach (var period in new[] { "hourly", "daily" })
            {
                if (response.Headers.TryGetValues($"x-rl-{period}-remaining", out var values) && values.FirstOrDefault() == "0" &&
                    response.Headers.TryGetValues($"x-rl-{period}-reset", out var dates) &&
                    DateTimeOffset.TryParse(dates.FirstOrDefault(), out var reset) && reset > nextRequest)
                    nextRequest = reset;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter?.Date ?? now.Add(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
                if (retry > nextRequest) nextRequest = retry;
            }
            return response;
        }
        finally { gate.Release(); }
    }
}
