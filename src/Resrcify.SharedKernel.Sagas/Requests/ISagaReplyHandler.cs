using System.Threading;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.Sagas.Requests;

/// <summary>
/// Takes the replies to sagas' requests answered with a <typeparamref name="TResponse"/> (and the failures of the kind
/// it is registered for): outside the saga, so a saga's many replies never contend for its row. Registered with
/// <c>AddReplyHandler</c>; resolved from the reply's DI scope.
/// </summary>
/// <remarks>
/// Change what the reply settles in the DbContext and don't save: the reply is saved in one transaction with the
/// request's removal. Delivery is at least once, so a reply may come twice: handle a repeat as a no-op.
/// </remarks>
public interface ISagaReplyHandler<TResponse>
    where TResponse : class
{
    Task HandleAsync(SagaReply<TResponse> reply, CancellationToken cancellationToken);
}
