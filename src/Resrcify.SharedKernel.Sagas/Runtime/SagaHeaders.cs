using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>The headers of the messages a saga sends itself (its timeouts and <c>SendLocal</c>s).</summary>
public static class SagaHeaders
{
    /// <summary>The id of the saga the message is for: every message type of a saga correlates by it.</summary>
    public const string SagaId = "resrcify-saga-id";

    /// <summary>On a timeout: its name, as the saga scheduled it.</summary>
    public const string TimeoutName = "resrcify-saga-timeout-name";

    /// <summary>On a timeout: its ticket (<see cref="Data.SagaTimeoutTicket.Id"/>).</summary>
    public const string TimeoutTicket = "resrcify-saga-timeout-ticket";

    /// <summary>The saga id the message carries, if any.</summary>
    public static Guid? SagaIdOf(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        return headers.TryGetValue(SagaId, out var value) && Guid.TryParse(value, out var id)
            ? id
            : null;
    }

    /// <summary>The timeout's name and ticket, when the message is a timeout.</summary>
    internal static (string Name, Guid Ticket)? TimeoutOf(IReadOnlyDictionary<string, string> headers)
        => headers.TryGetValue(TimeoutName, out var name) &&
            headers.TryGetValue(TimeoutTicket, out var value) &&
            Guid.TryParse(value, out var ticket)
            ? (name, ticket)
            : null;
}
