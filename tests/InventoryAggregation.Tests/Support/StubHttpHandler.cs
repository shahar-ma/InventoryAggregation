namespace InventoryAggregation.Tests.Support;

using System.Collections.Concurrent;
using System.Net;
using System.Text;

/// <summary>Scriptable primary <see cref="HttpMessageHandler"/>: the responder gets (request, 1-based call number, token).</summary>
/// <param name="responder">
/// Callback invoked for each outgoing request, receiving the <see cref="HttpRequestMessage"/>, the 1-based call
/// number, and the request <see cref="CancellationToken"/>.
/// </param>
internal sealed class StubHttpHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
    : HttpMessageHandler
{
    private readonly ConcurrentQueue<RequestSnapshot> requests = new();
    private int callCount;

    /// <summary>Gets the call count.</summary>
    public int CallCount => Volatile.Read(ref callCount);

    /// <summary>Gets a list of requests.</summary>
    public IReadOnlyCollection<RequestSnapshot> Requests => requests;

    /// <summary>
    /// Creates an <see cref="HttpResponseMessage"/> containing UTF-8 JSON content with the specified status code.
    /// </summary>
    /// <param name="body">The JSON string payload to write to the response body.</param>
    /// <param name="status">The HTTP status code for the response; defaults to <see cref="HttpStatusCode.OK"/>.</param>
    /// <returns>A configured <see cref="HttpResponseMessage"/> with <c>application/json</c> media type.</returns>
    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
    new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Call n gets steps[n-1]; once the script runs out, the last step repeats.</summary>
    /// <param name="steps">Ordered step delegates used for sequential invocations.</param>
    /// <returns>A responder delegate that dispatches calls to the corresponding script step.</returns>
    public static Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> Script(
        params Func<CancellationToken, Task<HttpResponseMessage>>[] steps) =>
        (_, callNumber, token) => steps[Math.Min(callNumber, steps.Length) - 1](token);

    /// <summary>
    /// Send an HTTP request as an asynchronous operation.
    /// </summary>
    /// <param name="request">The HTTP request message to send.</param>
    /// <param name="cancellationToken">The cancellation token to cancel operation.</param>
    /// <returns>The task object representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentNullException">The request was null.</exception>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var callNumber = Interlocked.Increment(ref callCount);
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        requests.Enqueue(new RequestSnapshot(request.RequestUri!, headers));
        return responder(request, callNumber, cancellationToken);
    }
}
