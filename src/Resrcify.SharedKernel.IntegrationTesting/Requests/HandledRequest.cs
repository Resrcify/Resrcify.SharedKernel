using System;

namespace Resrcify.SharedKernel.IntegrationTesting.Requests;

/// <summary>A request a test host's mediator handled, and how it finished.</summary>
/// <param name="Sequence">Its place among everything recorded (entering and finishing), from 1.</param>
/// <param name="Request">The request.</param>
/// <param name="Response">Its answer (a <c>Result</c> for a command); null when it threw.</param>
/// <param name="Exception">What it threw; null when it answered.</param>
public sealed record HandledRequest(
    long Sequence,
    object Request,
    object? Response,
    Exception? Exception);

/// <summary>A step of a request through the recording behavior (<see cref="HandledRequests.StepsOf{TRequest}"/>).</summary>
public enum HandlingStep
{
    /// <summary>It reached the recording behavior.</summary>
    Entered,

    /// <summary>It came back out, answered or thrown.</summary>
    Left,
}

/// <summary>Where <c>RecordHandledRequests</c> puts its behavior in the host's pipeline.</summary>
public enum HandledRequestsPosition
{
    /// <summary>Outside every other behavior: a command is recorded once its unit of work has committed.</summary>
    Outermost,

    /// <summary>Inside every other behavior, right around the handler (its locks and transaction around it).</summary>
    Innermost,
}
