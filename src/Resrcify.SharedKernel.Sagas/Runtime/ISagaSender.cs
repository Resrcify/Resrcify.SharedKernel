namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// Sends messages to the service's own sagas from outside a saga (a command handler, a domain event handler): through
/// the outbox, in the caller's save, so the message goes out only if what the caller saved committed. A message that
/// starts a saga (<c>Initially</c>) starts it; one for a saga that runs already is handled by it.
/// </summary>
public interface ISagaSender
{
    /// <summary>
    /// Sends <paramref name="message"/> to the service's input queue once the scope's DbContext has saved: it adds an
    /// outbox message to the context and doesn't save it (the caller's unit of work does).
    /// </summary>
    void SendLocal(object message);
}
