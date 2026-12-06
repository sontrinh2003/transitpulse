using System.Net;
using Google.Protobuf;
using TransitPulse.Worker;
using static TransitPulse.Tests.FeedBuilder;

namespace TransitPulse.Tests.Worker;

public class LiveFeedSourceTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static readonly Settings Live = TestSettings.Load(("FEED_MODE", "live"), ("TRANSIT_API_KEY", "secret-key"));

    [Fact]
    public async Task Live_SendsKeyHeaderAndParses()
    {
        var bytes = Feed(Trip("t1", "r1", new StopUpdate("FSS"))).ToByteArray();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var fetch = await new LiveFeedSource(new HttpClient(handler), Live).FetchAsync(CancellationToken.None);

        fetch.Error.ShouldBeNull();
        fetch.TripUpdates!.Entity[0].Id.ShouldBe("t1");
        handler.Requests.Count.ShouldBe(2);
        handler.Requests.ShouldAllBe(r => r.Headers.GetValues("KeyID").Single() == "secret-key");
        handler.Requests.Select(r => r.RequestUri!.ToString()).ShouldBe([Live.FeedTripUpdatesUrl, Live.FeedServiceAlertsUrl]);
    }

    [Fact]
    public async Task Live_Non2xx_ReturnsError()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var fetch = await new LiveFeedSource(new HttpClient(handler), Live).FetchAsync(CancellationToken.None);
        fetch.Error.ShouldBe("Trip updates feed: HTTP 429");
        fetch.TripUpdates.ShouldBeNull();
    }

    [Fact]
    public async Task Live_MalformedBody_ReturnsError()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent("<html>not protobuf</html>"u8.ToArray()) });
        var fetch = await new LiveFeedSource(new HttpClient(handler), Live).FetchAsync(CancellationToken.None);
        fetch.Error!.ShouldStartWith("Trip updates feed: invalid data");
    }

    [Fact]
    public async Task Live_Error_NeverContainsKey()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("connection refused"));
        var fetch = await new LiveFeedSource(new HttpClient(handler), Live).FetchAsync(CancellationToken.None);
        fetch.Error!.ShouldNotContain("secret-key");
        fetch.Error!.ShouldContain("connection refused");
    }
}
