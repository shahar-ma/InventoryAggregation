namespace InventoryAggregation.Api.Infrastructure;

using InventoryAggregation.Api.Inventory;

/// <summary>
/// High-performance (source-free <see cref="LoggerMessage"/>) log methods for the service. Event ids are unique per message:
/// 1001-1010 upstream calls and page validation, 1010-1019 dataset cache and refresh, 1020-1029 request security.
/// </summary>
internal static class InventoryLoggingExtensions
{
    private static readonly Action<ILogger, int, Exception?> LogApiPageCallCanceledDelegate =
    LoggerMessage.Define<int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1001, nameof(LogApiPageCallCanceled)),
        formatString: "Inventory API call for page {Page} was cancelled by a timeout.");

    private static readonly Action<ILogger, int, Exception?> LogApiPageCallFailureDelegate =
    LoggerMessage.Define<int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1002, nameof(LogApiPageCallFailure)),
        formatString: "Transport failure calling the inventory API for page {Page}.");

    private static readonly Action<ILogger, int, int, Exception?> LogApiPageCallFailureWithStatusDelegate =
    LoggerMessage.Define<int, int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1003, nameof(LogApiPageCallFailureWithStatus)),
        formatString: "Inventory API returned HTTP {StatusCode} for page {Page}.");

    private static readonly Action<ILogger, int, Exception?> LogApiPageCallRejectedDelegate =
    LoggerMessage.Define<int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1004, nameof(LogApiPageCallRejected)),
        formatString: "Inventory API call for page {Page} was rejected by the resilience pipeline.");

    private static readonly Action<ILogger, int, Exception?> LogApiPageCallReturnInvalidContentDelegate =
    LoggerMessage.Define<int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1005, nameof(LogApiPageCallReturnInvalidContent)),
        formatString: "Inventory API returned an unreadable body for page {Page}.");

    private static readonly Action<ILogger, int, Exception?> LogApiPageCallTimeoutDelegate =
    LoggerMessage.Define<int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1006, nameof(LogApiPageCallTimeout)),
        formatString: "Inventory API call for page {Page} timed out.");

    private static readonly Action<ILogger, InventoryDataFailure, DateTimeOffset, Exception?> LogGetOrCreateReportFailureDelegate =
        LoggerMessage.Define<InventoryDataFailure, DateTimeOffset>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1007, nameof(LogGetOrCreateReportFailure)),
        formatString: "Upstream refresh failed ({Failure}); serving stale inventory batch fetched at {FetchedAtUtc}.");

    private static readonly Action<ILogger, int, int, int, string, Exception?> LogPageFailedValidationDelegate =
        LoggerMessage.Define<int, int, int, string>(
        logLevel: LogLevel.Information,
        eventId: new EventId(1008, nameof(LogPageFailedValidation)),
        formatString: "Page {Page} failed validation (attempt {Attempt} of {MaxAttempts}): {Problem}");

    private static readonly Action<ILogger, int, int, int, Exception?> LogRetrievedRecordsDelegate =
        LoggerMessage.Define<int, int, int>(
        logLevel: LogLevel.Information,
        eventId: new EventId(1009, nameof(LogRetrievedRecords)),
        formatString: "Retrieved {RecordCount} records from {PageCount} page(s); {Duplicates} duplicate(s) discarded.");

    private static readonly Action<ILogger, int, int, int, Exception?> LogUnexpectedPageSizeDelegate =
        LoggerMessage.Define<int, int, int>(
        logLevel: LogLevel.Warning,
        eventId: new EventId(1010, nameof(LogUnexpectedPageSize)),
        formatString: "Page {Page}: expected {ExpectedCount} records but received {ActualCount}; continuing with the records received, so the report may be incomplete.");

    /// <summary>Logs that an upstream call was cancelled by a timeout rather than by the caller.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that was being requested.</param>
    /// <param name="exception">The cancellation exception.</param>
    internal static void LogApiPageCallCanceled(this ILogger logger, int page, Exception? exception = null)
        => LogApiPageCallCanceledDelegate(logger, page, exception);

    /// <summary>Logs a transport-level failure (connection refused, reset, DNS).</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that was being requested.</param>
    /// <param name="exception">The transport exception.</param>
    internal static void LogApiPageCallFailure(this ILogger logger, int page, Exception? exception = null)
        => LogApiPageCallFailureDelegate(logger, page, exception);

    /// <summary>Logs a non-success HTTP status returned by the upstream.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="status">The HTTP status code.</param>
    /// <param name="page">The page that was being requested.</param>
    /// <param name="exception">An optional related exception.</param>
    internal static void LogApiPageCallFailureWithStatus(this ILogger logger, int status, int page, Exception? exception = null)
        => LogApiPageCallFailureWithStatusDelegate(logger, status, page, exception);

    /// <summary>Logs that the resilience pipeline (open circuit, rate limiter) rejected a call before it was sent.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that was being requested.</param>
    /// <param name="exception">The rejection exception.</param>
    internal static void LogApiPageCallRejected(this ILogger logger, int page, Exception? exception = null)
        => LogApiPageCallRejectedDelegate(logger, page, exception);

    /// <summary>Logs that the upstream returned a body that could not be read as the expected JSON.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that was being requested.</param>
    /// <param name="exception">The parsing exception.</param>
    internal static void LogApiPageCallReturnInvalidContent(this ILogger logger, int page, Exception? exception = null)
        => LogApiPageCallReturnInvalidContentDelegate(logger, page, exception);

    /// <summary>Logs that an upstream call exceeded the resilience pipeline's time limits.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that was being requested.</param>
    /// <param name="exception">The timeout exception.</param>
    internal static void LogApiPageCallTimeout(this ILogger logger, int page, Exception? exception = null)
        => LogApiPageCallTimeoutDelegate(logger, page, exception);

    /// <summary>
    /// Log that getting or creating a report failed.
    /// </summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="failure">The type of failure failure.</param>
    /// <param name="fetchedAtUtc">The time of requesting the report.</param>
    /// <param name="exception">An optional related exception.</param>
    internal static void LogGetOrCreateReportFailure(this ILogger logger, InventoryDataFailure failure, DateTimeOffset fetchedAtUtc, Exception? exception = null)
        => LogGetOrCreateReportFailureDelegate(logger, failure, fetchedAtUtc, exception);

    /// <summary>Logs that a page failed content validation and will be re-fetched (or abandoned after the last attempt).</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that failed.</param>
    /// <param name="attempt">The attempt that just failed, starting at 1.</param>
    /// <param name="maxAttempts">The configured number of attempts.</param>
    /// <param name="problem">What was wrong with the page.</param>
    /// <param name="exception">An optional related exception.</param>
    internal static void LogPageFailedValidation(this ILogger logger, int page, int attempt, int maxAttempts, string problem, Exception? exception = null)
        => LogPageFailedValidationDelegate(logger, page, attempt, maxAttempts, problem, exception);

    /// <summary>Logs a summary of a completed dataset retrieval.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="count">The number of unique records retrieved.</param>
    /// <param name="length">The number of pages walked.</param>
    /// <param name="duplicates">The number of duplicates discarded.</param>
    /// <param name="exception">An optional related exception.</param>
    internal static void LogRetrievedRecords(this ILogger logger, int count, int length, int duplicates, Exception? exception = null)
        => LogRetrievedRecordsDelegate(logger, count, length, duplicates, exception);

    /// <summary>Logs a warning that a page held a different number of records than its position implies.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="page">The page that held an unexpected number of records.</param>
    /// <param name="expectedCount">The number of records the page should hold.</param>
    /// <param name="actualCount">The number of records it actually held.</param>
    /// <param name="exception">An optional related exception.</param>
    internal static void LogUnexpectedPageSize(this ILogger logger, int page, int expectedCount, int actualCount, Exception? exception = null)
        => LogUnexpectedPageSizeDelegate(logger, page, expectedCount, actualCount, exception);
}
