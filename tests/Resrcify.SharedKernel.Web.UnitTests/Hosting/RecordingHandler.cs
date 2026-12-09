using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.Web.UnitTests.Hosting;

/// <summary>
/// The upstream of an HTTP client under test that answers each call as the script says (by call number, from 1) and
/// keeps what it was sent: the URI, the authorization header and the body.
/// </summary>
internal sealed class RecordingHandler(
    Func<int, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    private readonly ConcurrentQueue<Received> _received = new();

    private int _calls;

    public RecordingHandler(Func<int, HttpResponseMessage> respond)
        : this(call => Task.FromResult(respond(call)))
    {
    }

    public int Calls => Volatile.Read(ref _calls);

    public Received[] Requests => [.. _received];

    public static HttpResponseMessage Json(
        HttpStatusCode status,
        string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken);
        _received.Enqueue(new Received(request.RequestUri, request.Headers.Authorization?.ToString(), body));
        var response = await respond(call);
        response.RequestMessage = request;
        return response;
    }

    internal sealed record Received(
        Uri? Uri,
        string? Authorization,
        string? Body);
}
