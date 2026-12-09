using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Results.Serialization;

/// <summary>
/// Writes and reads <see cref="Result"/>, <see cref="Result{TValue}"/> and <see cref="Outcome{TValue, TError}"/> as
/// <c>{ "isSuccess", "isFailure", "errors", "value" }</c> (names follow the serializer's naming policy). A failure is
/// written without a value, so serializing one doesn't touch <see cref="Result{TValue}.Value"/> (which throws on a
/// failure). Reading matches names case-insensitively, as written (<c>IsSuccess</c>) or as the naming policy writes them
/// (<c>is_success</c>), and goes through <c>Result.Success</c> / <c>Result.Failure</c>, so a payload that breaks a
/// result's rules (a failure without errors, a null error) is rejected.
/// </summary>
internal sealed class ResultJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert == typeof(Result)
            || typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Result<>)
            || typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Outcome<,>);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        if (typeToConvert == typeof(Result))
            return new ResultConverter();

        return typeToConvert.GetGenericTypeDefinition() == typeof(Outcome<,>)
            ? (JsonConverter?)Activator.CreateInstance(
                typeof(OutcomeConverter<,>).MakeGenericType(typeToConvert.GenericTypeArguments))
            : (JsonConverter?)Activator.CreateInstance(
                typeof(ValueResultConverter<>).MakeGenericType(typeToConvert.GenericTypeArguments[0]));
    }

    private sealed class ResultConverter : JsonConverter<Result>
    {
        public override Result Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var (isSuccess, errors) = ResultJson.Read<object>(ref reader, options, out _);
            return ResultJson.Create(() => isSuccess ? Result.Success() : Result.Failure(errors));
        }

        public override void Write(Utf8JsonWriter writer, Result value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            ResultJson.WriteState(writer, value, options);
            writer.WriteEndObject();
        }
    }

    private sealed class ValueResultConverter<TValue> : JsonConverter<Result<TValue>>
    {
        public override Result<TValue> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var (isSuccess, errors) = ResultJson.Read(ref reader, options, out TValue? value);
            return ResultJson.Create(() => isSuccess ? Result.Success(value!) : Result.Failure<TValue>(errors));
        }

        public override void Write(Utf8JsonWriter writer, Result<TValue> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            if (value.IsSuccess)
            {
                writer.WritePropertyName(ResultJson.Name("Value", options));
                JsonSerializer.Serialize(writer, value.Value, options);
            }
            ResultJson.WriteState(writer, value, options);
            writer.WriteEndObject();
        }
    }

    // Written as the Result<TValue> it converts to, so any service reads it as one. The wire carries no error class:
    // read back, a typed error is a failure holding it (the Failure case), with its code, message and type.
    private sealed class OutcomeConverter<TValue, TError> : JsonConverter<Outcome<TValue, TError>>
        where TError : Error
    {
        public override Outcome<TValue, TError> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var (isSuccess, errors) = ResultJson.Read(ref reader, options, out TValue? value);
            return ResultJson.Create(() => isSuccess
                ? Outcome<TValue, TError>.FromValue(value!)
                : Outcome<TValue, TError>.FromFailure(new Failure(errors)));
        }

        public override void Write(Utf8JsonWriter writer, Outcome<TValue, TError> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            if (value.IsSuccess)
            {
                writer.WritePropertyName(ResultJson.Name("Value", options));
                JsonSerializer.Serialize(writer, value.Value, options);
            }

            ResultJson.WriteState(writer, value, options);
            writer.WriteEndObject();
        }
    }
}

internal static class ResultJson
{
    public static string Name(string name, JsonSerializerOptions options)
        => options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    public static void WriteState<TResult>(Utf8JsonWriter writer, TResult result, JsonSerializerOptions options)
        where TResult : IResultState
    {
        writer.WriteBoolean(Name("IsSuccess", options), result.IsSuccess);
        writer.WriteBoolean(Name("IsFailure", options), result.IsFailure);
        writer.WritePropertyName(Name("Errors", options));
        JsonSerializer.Serialize(writer, result.Errors, options);
    }

    public static (bool IsSuccess, IReadOnlyList<Error> Errors) Read<TValue>(
        ref Utf8JsonReader reader,
        JsonSerializerOptions options,
        out TValue? value)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("A result is a JSON object.");

        value = default;
        bool? isSuccess = null;
        IReadOnlyList<Error> errors = [];

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var property = reader.GetString();
            reader.Read();

            if (Is(property, "IsSuccess", options))
                isSuccess = reader.GetBoolean();
            else if (Is(property, "Errors", options))
                errors = JsonSerializer.Deserialize<Error[]>(ref reader, options) ?? [];
            else if (Is(property, "Value", options))
                value = JsonSerializer.Deserialize<TValue>(ref reader, options);
            else
                reader.Skip();
        }

        return isSuccess is { } success
            ? (success, errors)
            : throw new JsonException("A result needs \"isSuccess\".");
    }

    // The name as written by WriteState (through the naming policy), or as is: a payload written without the policy (or
    // before it was set) still reads.
    private static bool Is(string? property, string name, JsonSerializerOptions options)
        => string.Equals(property, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(property, Name(name, options), StringComparison.OrdinalIgnoreCase);

    // A payload that breaks a result's rules is bad JSON to the caller, not an argument error.
    public static TResult Create<TResult>(Func<TResult> create)
    {
        try
        {
            return create();
        }
        catch (ArgumentException exception)
        {
            throw new JsonException(exception.Message, exception);
        }
    }
}
