namespace InventoryAggregation.Tests.Support;

using System.Diagnostics.CodeAnalysis;
using System.Net;

/// <summary>Building blocks for <see cref="StubHttpHandler.Script"/>.</summary>
[ExcludeFromCodeCoverage]
internal static class Steps
{
    /// <summary>Never answers; only the pipeline's timeout (or the caller) can end it.</summary>
    /// <returns>Nothing.</returns>
    /// <exception cref="InvalidOperationException">Unreachable Code.</exception>
    public static Func<CancellationToken, Task<HttpResponseMessage>> Hang() =>
        async token =>
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
            throw new InvalidOperationException("unreachable");
        };

    /// <summary>
    /// Creates a step delegate that returns a JSON <see cref="HttpResponseMessage"/> response.
    /// </summary>
    /// <param name="body">Optional raw JSON payload; defaults to <see cref="TestData.SinglePageJson"/> when <see langword="null"/>.</param>
    /// <returns>A delegate producing a JSON HTTP response when invoked.</returns>
    public static Func<CancellationToken, Task<HttpResponseMessage>> Ok(string? body = null) =>
        Respond(() => StubHttpHandler.Json(body ?? TestData.SinglePageJson));

    /// <summary>
    /// Wraps a synchronous response factory into an asynchronous script step delegate.
    /// </summary>
    /// <param name="make">The factory invoked to construct each <see cref="HttpResponseMessage"/>.</param>
    /// <returns>A delegate that returns the constructed response without consuming the cancellation token.</returns>
    public static Func<CancellationToken, Task<HttpResponseMessage>> Respond(Func<HttpResponseMessage> make) =>
        _ => Task.FromResult(make());

    /// <summary>
    /// Creates a step delegate that responds with the specified HTTP status code and an empty body.
    /// </summary>
    /// <param name="code">The <see cref="HttpStatusCode"/> to return.</param>
    /// <returns>A delegate producing the specified status response.</returns>
    public static Func<CancellationToken, Task<HttpResponseMessage>> Status(HttpStatusCode code) =>
        Respond(() => new HttpResponseMessage(code));

    /// <summary>
    /// Creates a step delegate that immediately throws the specified exception.
    /// </summary>
    /// <param name="exception">The exception instance to throw when the step executes.</param>
    /// <returns>A delegate that throws <paramref name="exception"/> upon invocation.</returns>
    public static Func<CancellationToken, Task<HttpResponseMessage>> Throw(Exception exception) =>
        _ => throw exception;
}
