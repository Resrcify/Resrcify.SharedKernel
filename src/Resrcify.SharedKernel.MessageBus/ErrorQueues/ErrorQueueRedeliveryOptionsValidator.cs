using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.MessageBus.RateLimitedQueues;

namespace Resrcify.SharedKernel.MessageBus.ErrorQueues;

/// <summary>
/// Checks the <see cref="ErrorQueueRedeliveryOptions"/> when the host starts, naming each key that is wrong: what the
/// redelivery assumes, so a bad value fails the start instead of a loop that never looks (an interval of 0) or never
/// redelivers (no waits).
/// </summary>
internal sealed class ErrorQueueRedeliveryOptionsValidator
    : IValidateOptions<ErrorQueueRedeliveryOptions>
{
    private static readonly TimeSpan LongestWait = RateLimitedQueueOptionsValidator.LongestWait;

    private static readonly string LongestWaitInDays = LongestWait.TotalDays.ToString("0.#", CultureInfo.InvariantCulture);

    public ValidateOptionsResult Validate(
        string? name,
        ErrorQueueRedeliveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        AddWaitFailures(failures, options.Waits);
        if (options.LookInterval <= TimeSpan.Zero || options.LookInterval > LongestWait)
            failures.Add(Failure(nameof(ErrorQueueRedeliveryOptions.LookInterval), $"must be positive and at most {LongestWaitInDays} days", options.LookInterval));
        if (options.MessagesPerLook < 1)
            failures.Add(Failure(nameof(ErrorQueueRedeliveryOptions.MessagesPerLook), "must be at least 1", options.MessagesPerLook));

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void AddWaitFailures(
        List<string> failures,
        IReadOnlyList<TimeSpan>? waits)
    {
        const string waitsKey = nameof(ErrorQueueRedeliveryOptions.Waits);
        if (waits is null || waits.Count == 0)
        {
            failures.Add($"{Key(waitsKey)} must have at least one wait (one per redelivery); it has none.");
            return;
        }

        for (var index = 0; index < waits.Count; index++)
        {
            if (waits[index] < TimeSpan.Zero || waits[index] > LongestWait)
                failures.Add(Failure($"{waitsKey}:{index}", $"must be between 0 and {LongestWaitInDays} days", waits[index]));
        }
    }

    private static string Failure(
        string key,
        string rule,
        object? value)
        => string.Create(CultureInfo.InvariantCulture, $"{Key(key)} {rule}; it is {value}.");

    private static string Key(string key)
        => $"The error queue redelivery's {key}";
}
