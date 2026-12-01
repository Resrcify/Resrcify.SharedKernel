using System;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Sagas.Requests;

/// <summary>
/// The reply to a saga's request: the saga, the request's kind and item, and the response (or the responder's errors).
/// </summary>
/// <param name="SagaId">The saga that asked.</param>
/// <param name="Kind">The request's kind, as the saga asked.</param>
/// <param name="ItemKey">The item asked for.</param>
/// <param name="Result">The response, or the errors the responder answered with.</param>
/// <param name="IsLate">
/// Whether the saga had stopped waiting for it: its deadline had passed and the saga took it back
/// (<c>TakeExpiredAsync</c>), or it was answered already. A late reply is handled all the same.
/// </param>
public sealed record SagaReply<TResponse>(
    Guid SagaId,
    string Kind,
    string ItemKey,
    Result<TResponse> Result,
    bool IsLate)
    where TResponse : class;
