using System;
using System.Globalization;

namespace Resrcify.SharedKernel.Sagas.Requests;

/// <summary>
/// An ask's ticket in the item key a request carries (<c>&lt;item key&gt;#&lt;ticket&gt;</c>, the ticket in 32 hex
/// digits): the responder copies the item key onto its reply unchanged, so the reply names the ask it answers.
/// </summary>
internal static class SagaRequestTicket
{
    private const char Separator = '#';

    private const int TicketLength = 32;

    public static string Format(string itemKey, Guid ticket)
        => string.Create(CultureInfo.InvariantCulture, $"{itemKey}{Separator}{ticket:N}");

    /// <summary>The item key and the ticket of <paramref name="headerItemKey"/>; the whole key and no ticket when it carries none.</summary>
    public static (string ItemKey, Guid? Ticket) Parse(string headerItemKey)
    {
        ArgumentNullException.ThrowIfNull(headerItemKey);
        var at = headerItemKey.Length - TicketLength - 1;
        if (at >= 0 &&
            headerItemKey[at] == Separator &&
            Guid.TryParseExact(headerItemKey.AsSpan(at + 1), "N", out var ticket))
            return (headerItemKey[..at], ticket);
        return (headerItemKey, null);
    }
}
