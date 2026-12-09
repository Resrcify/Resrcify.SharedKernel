using System;

namespace Resrcify.SharedKernel.Results.Primitives;

public class Error
    : IEquatable<Error>
{
    public static readonly Error None = new(
        string.Empty,
        string.Empty,
        ErrorType.Failure);
    public static readonly Error NullValue = new(
        ErrorCodes.General.NullValue,
        "The specified result value is null.",
        ErrorType.Failure);
    public static readonly Error EmptyInput = new(
        ErrorCodes.General.EmptyInput,
        "The specified input collection is empty.",
        ErrorType.Failure);

    /// <summary>
    /// The error of a result that was never made: <c>default(Result)</c> and <c>default(Result&lt;T&gt;)</c> are failures
    /// with it, so a result nobody set can't pass for a success.
    /// </summary>
    public static readonly Error Uninitialized = new(
        ErrorCodes.General.Uninitialized,
        "The result was never made: it is the default value of its type.",
        ErrorType.Failure);
    public static Error Validation(
        string code,
        string message)
        => new(
        code,
        message,
        ErrorType.Validation);

    public static Error NotFound(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.NotFound);

    public static Error Conflict(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.Conflict);

    public static Error Unauthorized(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.Unauthorized);

    public static Error Forbidden(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.Forbidden);

    public static Error Timeout(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.Timeout);

    public static Error RateLimit(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.RateLimit);

    public static Error ExternalFailure(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.ExternalFailure);

    public static Error Failure(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.Failure);

    public static Error Unprocessable(
        string code,
        string message)
        => new(
            code,
            message,
            ErrorType.Unprocessable);
    public Error(
        string code,
        string message,
        ErrorType type)
    {
        Code = code;
        Message = message;
        Type = type;
    }

    public string Code { get; init; }
    public string Message { get; init; }
    public ErrorType Type { get; init; }

    /// <summary>The error as text, <c>"Code: Message"</c> (see <see cref="ToString"/>).</summary>
    /// <remarks>For the code alone, use <see cref="Code"/>; for the message alone, <see cref="Message"/>.</remarks>
    public static implicit operator string(
        Error error)
        => error.ToString();

    public static bool operator ==(
        Error? a,
        Error? b)
    {
        if (a is null && b is null)
            return true;

        if (a is null || b is null)
            return false;

        return a.Equals(b);
    }

    public static bool operator !=(
        Error? a,
        Error? b)
        => !(a == b);

    public virtual bool Equals(
        Error? other)
        => other is not null &&
            Code == other.Code &&
            Message == other.Message &&
            Type == other.Type;

    public override bool Equals(
        object? obj)
        => obj is Error error &&
            Equals(error);

    public override int GetHashCode()
        => HashCode.Combine(
            Code,
            Message,
            Type);

    /// <summary><c>"Code: Message"</c>, or the code alone when there is no message (<see cref="None"/> is empty).</summary>
    public override string ToString()
        => string.IsNullOrEmpty(Message)
            ? Code
            : $"{Code}: {Message}";
}
