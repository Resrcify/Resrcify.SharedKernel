using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Rebus.Messages;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.MessageBus.Serialization;

namespace Resrcify.SharedKernel.MessageBus.ErrorQueues;

/// <summary>Reads a stored message's headers, and turns it into a <see cref="FailedMessage"/>.</summary>
internal static class StoredMessageHeaders
{
    /// <summary>When the message went to the error queue (round-trip UTC), stamped as it goes there.</summary>
    public const string DeadLetteredOn = "resrcify-dead-lettered-on";

    /// <summary>How many times the error queue's redelivery moved the message back.</summary>
    public const string RedeliveryCount = "resrcify-redelivery-count";

    /// <summary>When the error queue's redelivery last moved the message back (round-trip UTC).</summary>
    public const string RedeliveredOn = "resrcify-redelivered-on";

    /// <summary>
    /// The headers a message loses when it is moved back: why it failed, where and when (Rebus' dead-letter headers, and
    /// <see cref="DeadLetteredOn"/>), and the broker's count of its deliveries from the error queue.
    /// </summary>
    private static readonly HashSet<string> ErrorHeaders =
    [
        with(StringComparer.Ordinal),
        Headers.ErrorDetails,
        Headers.SourceQueue,
        DeadLetteredOn,
        "x-delivery-count",
    ];

    public static string? IdOf(StoredMessage message)
        => message.Headers.GetValueOrDefault(Headers.MessageId);

    public static string? TypeOf(StoredMessage message)
        => message.Headers.GetValueOrDefault(Headers.Type);

    public static string? SourceQueueOf(StoredMessage message)
        => message.Headers.GetValueOrDefault(Headers.SourceQueue);

    /// <summary>Whether a header is one a message loses when it is moved back.</summary>
    public static bool IsErrorHeader(string name)
        => ErrorHeaders.Contains(name);

    /// <summary>
    /// The headers of a message moved back: those it keeps, and <paramref name="added"/>, replacing any of the same
    /// name.
    /// </summary>
    public static Dictionary<string, string> MovedBack(
        IReadOnlyDictionary<string, string> headers,
        IReadOnlyDictionary<string, string>? added)
    {
        var kept = headers
            .Where(header => !IsErrorHeader(header.Key))
            .ToDictionary(header => header.Key, header => header.Value, StringComparer.Ordinal);
        foreach (var (name, value) in added ?? new Dictionary<string, string>())
            kept[name] = value;
        return kept;
    }

    /// <summary>How many times the redelivery moved the message back: 0 when it never did (or the header is unreadable).</summary>
    public static int RedeliveriesOf(StoredMessage message)
        => message.Headers.TryGetValue(RedeliveryCount, out var count)
            && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var redeliveries)
                ? redeliveries
                : 0;

    /// <summary>When the message went to the error queue, if it was stamped (by this package, as it went there).</summary>
    public static DateTimeOffset? DeadLetteredOnOf(StoredMessage message)
        => TimeOf(message, DeadLetteredOn);

    /// <summary>A time as the headers carry it: round-trip, UTC.</summary>
    public static string FormatTime(DateTimeOffset time)
        => time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static FailedMessage ToFailedMessage(StoredMessage message)
    {
        var body = Unzipped(message);
        return new FailedMessage(
            IdOf(message) ?? string.Empty,
            TypeOf(message),
            SourceQueueOf(message),
            message.Headers.GetValueOrDefault(Headers.ErrorDetails),
            SentOn(message),
            message.Headers,
            Text(message, body),
            body);
    }

    // The body unzipped, when it was gzipped and unzips; otherwise as stored.
    private static ReadOnlyMemory<byte> Unzipped(StoredMessage message)
    {
        if (!MessageCompression.IsGzipped(message.Headers))
            return message.Body;
        try
        {
            return MessageCompression.Unzip(message.Body.ToArray());
        }
        catch (InvalidDataException)
        {
            return message.Body;
        }
    }

    // JSON and text bodies, as text; others (e.g. a binary serialization) have none.
    private static string? Text(StoredMessage message, ReadOnlyMemory<byte> body)
    {
        var contentType = message.Headers.GetValueOrDefault(Headers.ContentType);
        if (contentType is null)
            return null;
        var isText = contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
        if (!isText)
            return null;
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(body.Span);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static DateTimeOffset? SentOn(StoredMessage message)
        => TimeOf(message, Headers.SentTime);

    private static DateTimeOffset? TimeOf(
        StoredMessage message,
        string header)
        => message.Headers.TryGetValue(header, out var value)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
                ? time.ToUniversalTime()
                : null;
}
