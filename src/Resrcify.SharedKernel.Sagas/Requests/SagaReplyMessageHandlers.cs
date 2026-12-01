using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rebus.Extensions;
using Rebus.Handlers;
using Rebus.Pipeline;
using Resrcify.SharedKernel.MessageBus.ScatterGather;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.UnitOfWork.Primitives;

namespace Resrcify.SharedKernel.Sagas.Requests;

/// <summary>
/// The Rebus handler of a <typeparamref name="TResponse"/> answering a saga's request (it carries the scatter headers):
/// removes the request and runs the service's <see cref="ISagaReplyHandler{TResponse}"/>, saved in one transaction. A
/// <typeparamref name="TResponse"/> without the headers isn't a saga's reply: left alone.
/// </summary>
internal sealed class SagaReplyMessageHandler<TDbContext, TResponse>(
    TDbContext context,
    ISagaReplyHandler<TResponse> handler)
    : IHandleMessages<TResponse>
    where TDbContext : DbContext
    where TResponse : class
{
    public Task Handle(TResponse message)
    {
        var messageContext = MessageContext.Current;
        if (messageContext is null ||
            !SagaReplyHeaders.TryRead(messageContext.Headers, out SagaReplyAddress address))
            return Task.CompletedTask;
        return SagaReplies.HandleAsync(
            context,
            handler,
            address,
            Result.Success(message),
            messageContext.GetCancellationToken());
    }
}

/// <summary>
/// The Rebus handler of a responder's <see cref="ScatterRequestFailed"/> to a saga's request: the failure goes to the
/// reply handler of the request's kind (<c>AddReplyHandler</c>). One of a kind nobody registered is logged and dropped.
/// </summary>
internal sealed partial class SagaFailedReplyMessageHandler(
    SagaReplyKinds kinds,
    IServiceProvider provider,
    ILogger<SagaFailedReplyMessageHandler> logger)
    : IHandleMessages<ScatterRequestFailed>
{
    public Task Handle(ScatterRequestFailed message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var messageContext = MessageContext.Current;
        if (messageContext is null ||
            !SagaReplyHeaders.TryRead(messageContext.Headers, out SagaReplyAddress address))
            return Task.CompletedTask;
        if (kinds.FailureDispatchOf(address.Kind) is not { } dispatch)
        {
            LogUnknownKind(logger, address.Kind, address.SagaId);
            return Task.CompletedTask;
        }

        return dispatch(
            provider,
            address,
            message.ToErrors(),
            messageContext.GetCancellationToken());
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A saga request of kind {Kind} (saga {SagaId}) failed, and no reply handler takes that kind: the failure is dropped")]
    private static partial void LogUnknownKind(ILogger logger, string kind, Guid sagaId);
}

/// <summary>Which saga request a reply answers: its saga, kind and item, and the ask's ticket (null: any ask of the item).</summary>
internal readonly record struct SagaReplyAddress(Guid SagaId, string Kind, string ItemKey, Guid? Ticket = null);

/// <summary>A reply's saga, item and kind, from the scatter headers its responder copied from the request.</summary>
internal static class SagaReplyHeaders
{
    public static bool TryRead(
        IReadOnlyDictionary<string, string> headers,
        out Guid sagaId,
        out string itemKey,
        out string kind)
    {
        kind = string.Empty;
        if (!ScatterHeaders.TryRead(headers, out sagaId, out itemKey) ||
            !headers.TryGetValue(ScatterHeaders.Kind, out var value))
            return false;
        kind = value;
        return true;
    }

    /// <summary>The reply's address: its item key without the ask's ticket, and the ticket (none from an ask without one).</summary>
    public static bool TryRead(
        IReadOnlyDictionary<string, string> headers,
        out SagaReplyAddress address)
    {
        address = default;
        if (!TryRead(headers, out var sagaId, out var itemKey, out var kind))
            return false;
        var (key, ticket) = SagaRequestTicket.Parse(itemKey);
        address = new SagaReplyAddress(sagaId, kind, key, ticket);
        return true;
    }
}

/// <summary>Settles one reply: the request removed and the service's handler run, in one transaction.</summary>
internal static class SagaReplies
{
    public static async Task HandleAsync<TDbContext, TResponse>(
        TDbContext context,
        ISagaReplyHandler<TResponse> handler,
        SagaReplyAddress address,
        Result<TResponse> result,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TResponse : class
    {
        var late = false;
        using var unitOfWork = new UnitOfWork<TDbContext>(context);
        await unitOfWork.ExecuteInTransactionAsync(
            async token =>
            {
                // Only the ask this reply answers: a reply to an earlier ask of the item, asked again since, is late
                // and leaves the newer ask waiting.
                var ticket = address.Ticket;
                var removed = await context.Set<SagaRequest>()
                    .Where(request =>
                        request.SagaId == address.SagaId &&
                        request.Kind == address.Kind &&
                        request.ItemKey == address.ItemKey &&
                        (ticket == null || request.Ticket == ticket))
                    .ExecuteDeleteAsync(token);
                late = removed == 0;
                var reply = new SagaReply<TResponse>(address.SagaId, address.Kind, address.ItemKey, result, late);
                await handler.HandleAsync(reply, token);
                await context.SaveChangesAsync(token);
            },
            cancellationToken: cancellationToken);
        SagaDiagnostics.RecordRequestAnswered(address.Kind, late);
    }
}
