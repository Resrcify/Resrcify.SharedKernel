namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>What became of a message a saga got, and whether its data is saved.</summary>
internal readonly record struct SagaOutcome(string Name, bool Saves)
{
    /// <summary>A rule ran: the data and its changes are saved.</summary>
    public static SagaOutcome Handled { get; } = new("handled", true);

    /// <summary>A rule ignores the message.</summary>
    public static SagaOutcome Ignored { get; } = new("ignored", false);

    /// <summary>No rule names the message in the saga's state.</summary>
    public static SagaOutcome Unexpected { get; } = new("unexpected", false);

    /// <summary>A timeout cancelled or replaced after it was sent.</summary>
    public static SagaOutcome StaleTimeout { get; } = new("stale_timeout", false);

    /// <summary>The saga had finished.</summary>
    public static SagaOutcome Finished { get; } = new("finished", false);

    /// <summary>A due timeout no rule takes (or one ignores): it is used up all the same, so the data is saved.</summary>
    public SagaOutcome ConsumingTimeout()
        => this with { Saves = true };
}
