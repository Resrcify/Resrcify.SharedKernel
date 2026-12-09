using System;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// Chains an <see cref="Outcome{TValue, TError}"/> as <see cref="ResultExtensions"/> chains a <see cref="Result{TValue}"/>:
/// a step runs on a success, and the typed error or the failure passes on unchanged, still its own case.
/// </summary>
public static class OutcomeExtensions
{
    /// <summary>The success's value mapped; the typed error or the failure passed on.</summary>
    public static Outcome<TOut, TError> Map<TIn, TOut, TError>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, TOut> mappingFunc)
        where TError : Error
        => outcome.IsSuccess
            ? Outcome<TOut, TError>.FromValue(mappingFunc(outcome.Value))
            : outcome.PassOn<TOut>();

    /// <inheritdoc cref="Map{TIn, TOut, TError}(Outcome{TIn, TError}, Func{TIn, TOut})"/>
    public static async Task<Outcome<TOut, TError>> Map<TIn, TOut, TError>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, Task<TOut>> asyncMappingFunc)
        where TError : Error
        => outcome.IsSuccess
            ? Outcome<TOut, TError>.FromValue(await asyncMappingFunc(outcome.Value))
            : outcome.PassOn<TOut>();

    /// <inheritdoc cref="Map{TIn, TOut, TError}(Outcome{TIn, TError}, Func{TIn, TOut})"/>
    public static async Task<Outcome<TOut, TError>> Map<TIn, TOut, TError>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, TOut> mappingFunc)
        where TError : Error
        => (await outcomeTask).Map(mappingFunc);

    /// <inheritdoc cref="Map{TIn, TOut, TError}(Outcome{TIn, TError}, Func{TIn, TOut})"/>
    public static async Task<Outcome<TOut, TError>> Map<TIn, TOut, TError>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, Task<TOut>> asyncMappingFunc)
        where TError : Error
        => await (await outcomeTask).Map(asyncMappingFunc);

    /// <summary>The next step's outcome on a success; the typed error or the failure passed on.</summary>
    public static Outcome<TOut, TError> Bind<TIn, TOut, TError>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, Outcome<TOut, TError>> func)
        where TError : Error
        => outcome.IsSuccess
            ? func(outcome.Value)
            : outcome.PassOn<TOut>();

    /// <inheritdoc cref="Bind{TIn, TOut, TError}(Outcome{TIn, TError}, Func{TIn, Outcome{TOut, TError}})"/>
    public static async Task<Outcome<TOut, TError>> Bind<TIn, TOut, TError>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, Task<Outcome<TOut, TError>>> asyncFunc)
        where TError : Error
        => outcome.IsSuccess
            ? await asyncFunc(outcome.Value)
            : outcome.PassOn<TOut>();

    /// <inheritdoc cref="Bind{TIn, TOut, TError}(Outcome{TIn, TError}, Func{TIn, Outcome{TOut, TError}})"/>
    public static async Task<Outcome<TOut, TError>> Bind<TIn, TOut, TError>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, Outcome<TOut, TError>> func)
        where TError : Error
        => (await outcomeTask).Bind(func);

    /// <inheritdoc cref="Bind{TIn, TOut, TError}(Outcome{TIn, TError}, Func{TIn, Outcome{TOut, TError}})"/>
    public static async Task<Outcome<TOut, TError>> Bind<TIn, TOut, TError>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, Task<Outcome<TOut, TError>>> asyncFunc)
        where TError : Error
        => await (await outcomeTask).Bind(asyncFunc);

    /// <summary>Runs <paramref name="action"/> with the success's value; the outcome itself, unchanged.</summary>
    public static Outcome<TIn, TError> Tap<TIn, TError>(
        this Outcome<TIn, TError> outcome,
        Action<TIn> action)
        where TError : Error
    {
        if (outcome.IsSuccess)
            action(outcome.Value);

        return outcome;
    }

    /// <inheritdoc cref="Tap{TIn, TError}(Outcome{TIn, TError}, Action{TIn})"/>
    public static async Task<Outcome<TIn, TError>> Tap<TIn, TError>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, Task> asyncAction)
        where TError : Error
    {
        if (outcome.IsSuccess)
            await asyncAction(outcome.Value);

        return outcome;
    }

    /// <inheritdoc cref="Tap{TIn, TError}(Outcome{TIn, TError}, Action{TIn})"/>
    public static async Task<Outcome<TIn, TError>> Tap<TIn, TError>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Action<TIn> action)
        where TError : Error
        => (await outcomeTask).Tap(action);

    /// <inheritdoc cref="Tap{TIn, TError}(Outcome{TIn, TError}, Action{TIn})"/>
    public static async Task<Outcome<TIn, TError>> Tap<TIn, TError>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, Task> asyncAction)
        where TError : Error
        => await (await outcomeTask).Tap(asyncAction);

    /// <summary>
    /// One answer per case, as a <c>switch</c> over the outcome: <paramref name="onSuccess"/> with the value,
    /// <paramref name="onError"/> with the typed error, <paramref name="onFailure"/> with the failure. An endpoint answers
    /// <c>outcome.Match(Results.Ok, HttpResultExtensions.ToProblemDetails, HttpResultExtensions.ToProblemDetails)</c>.
    /// </summary>
    public static TOut Match<TIn, TError, TOut>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, TOut> onSuccess,
        Func<TError, TOut> onError,
        Func<Failure, TOut> onFailure)
        where TError : Error
        => outcome.Fold(onSuccess, onError, onFailure);

    /// <inheritdoc cref="Match{TIn, TError, TOut}(Outcome{TIn, TError}, Func{TIn, TOut}, Func{TError, TOut}, Func{Failure, TOut})"/>
    public static Task<TOut> Match<TIn, TError, TOut>(
        this Outcome<TIn, TError> outcome,
        Func<TIn, Task<TOut>> onSuccess,
        Func<TError, Task<TOut>> onError,
        Func<Failure, Task<TOut>> onFailure)
        where TError : Error
        => outcome.Match<TIn, TError, Task<TOut>>(onSuccess, onError, onFailure);

    /// <inheritdoc cref="Match{TIn, TError, TOut}(Outcome{TIn, TError}, Func{TIn, TOut}, Func{TError, TOut}, Func{Failure, TOut})"/>
    public static async Task<TOut> Match<TIn, TError, TOut>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, TOut> onSuccess,
        Func<TError, TOut> onError,
        Func<Failure, TOut> onFailure)
        where TError : Error
        => (await outcomeTask).Match(onSuccess, onError, onFailure);

    /// <inheritdoc cref="Match{TIn, TError, TOut}(Outcome{TIn, TError}, Func{TIn, TOut}, Func{TError, TOut}, Func{Failure, TOut})"/>
    public static async Task<TOut> Match<TIn, TError, TOut>(
        this Task<Outcome<TIn, TError>> outcomeTask,
        Func<TIn, Task<TOut>> onSuccess,
        Func<TError, Task<TOut>> onError,
        Func<Failure, Task<TOut>> onFailure)
        where TError : Error
        => await (await outcomeTask).Match<TIn, TError, Task<TOut>>(onSuccess, onError, onFailure);
}
