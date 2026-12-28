# Resrcify.SharedKernel.Results

`Resrcify.SharedKernel.Results` provides a consistent Result pattern for success/failure flows, typed errors, and functional-style composition.

## Table of Contents

- [Resrcify.SharedKernel.Results](#resrcifysharedkernelresults)
  - [Table of Contents](#table-of-contents)
  - [What you get](#what-you-get)
  - [Prerequisites](#prerequisites)
  - [Install](#install)
    - [Option A: Project reference](#option-a-project-reference)
    - [Option B: NuGet package](#option-b-nuget-package)
  - [Quick Start](#quick-start)
  - [Usage guide](#usage-guide)
    - [Basic result flow](#basic-result-flow)
    - [The result types](#the-result-types)
    - [Returning without a cast](#returning-without-a-cast)
    - [Matching with switch](#matching-with-switch)
    - [A typed failure: Outcome](#a-typed-failure-outcome)
    - [Code generic over results](#code-generic-over-results)
    - [Results in JSON](#results-in-json)
    - [Combining results](#combining-results)
    - [Functional chaining](#functional-chaining)
    - [Logging an exception once](#logging-an-exception-once)
    - [Transient failures](#transient-failures)
  - [Common issues](#common-issues)
  - [Sample project](#sample-project)

## What you get

- Core primitives in `Primitives/`:
    - `Result` (a union of `Success` and `Failure`) and `Result<TValue>` (a union of `TValue` and `Failure`): structs,
      matched with a `switch` the compiler checks for every case
    - `Failure`: why a result failed, at least one `Error`
    - `Outcome<TValue, TError>`: a union of the value, a typed error of the use case's own and `Failure`
    - `IResultState` / `IResultState<TSelf>`: what every result answers, and the static `FromFailure` generic code makes
      a failure of any result type with
    - `Error`
    - `ErrorType`, with `IsTransient()`: `Failure`, `ExternalFailure`, `Timeout` and `RateLimit` may pass next time;
      `NotFound`, `Validation`, `Conflict`, `Unauthorized`, `Forbidden` and `Unprocessable` (well formed, but it breaks
      a rule of the operation: HTTP 422) are about the request (another try fails the same way). `ErrorTypeJsonConverter`
      reads a type this version doesn't know as `Failure`, so a newer service's errors stay readable. The message bus
      retries by it, the mediator's logging picks its level by it.
- Factory and composition helpers:
    - `Success(...)`, `Failure(...)`, `Create(...)`
    - `Combine(...)`
    - `Map(...)`, `Bind(...)`, `Tap(...)`, `Ensure(...)`, `Match(...)` (and `Map`, `Bind`, `Tap`, `Match` for an
      `Outcome`)
- Sync and async extension methods for fluent pipelines.
- `ErrorCodes`: the code of every error SharedKernel returns or answers with (`ErrorCodes.Http.Unreachable`,
  `ErrorCodes.Persistence.Concurrency`, `ErrorCodes.Request.Unhandled`, `ErrorCodes.Request.Unavailable`, ...), so a
  service matches `Error.Code` without a string of its own.
- `ErrorTypes.FromHttpStatus(int)` / `ToHttpStatus(ErrorType)`: the one mapping between an error type and an HTTP
  status (the Web package answers and reads responses by it).
- `Diagnostics/LoggedExceptions`: the convention that logs an exception at `Error` once across the packages that see
  it.
- `Diagnostics/TransientFailureException` and `Diagnostics/TransientFailures`: SharedKernel's one rule for whether an
  exception is transient (`IsTransient(exception)`), and `result.ThrowIfTransient()` to turn a transient failed result
  into an exception where a result can't be returned (an outbox handler, a job).

## Prerequisites

- .NET 11 SDK (C# 15, for `switch` over the result types as unions).

## Install

### Option A: Project reference

```xml
<ProjectReference Include="..\path\to\Resrcify.SharedKernel.Results.csproj" />
```

### Option B: NuGet package

```xml
<PackageReference Include="Resrcify.SharedKernel.Results" Version="<latest>" />
```

CLI:

```powershell
dotnet add package Resrcify.SharedKernel.Results
```

## Quick Start

```csharp
using Resrcify.SharedKernel.Results.Primitives;

public static Result<UserDto> GetUser(
    string userId)
{
    if (string.IsNullOrWhiteSpace(userId))
    {
        return Error.Validation(
            "User.InvalidId",
            "User id cannot be empty.");
    }

    UserDto? user = FindUser(userId);

    return user is null
        ? Error.NotFound("User.NotFound", $"User '{userId}' was not found.")
        : Result.Success(user);
}
```

## Usage guide

### Basic result flow

```csharp
Result<UserDto> result = GetUser(userId);

if (result.IsSuccess)
{
    return Result.Success(result.Value);
}

foreach (Error error in result.Errors)
{
    logger.LogWarning("{Code}: {Message}", error.Code, error.Message);
}

return Result.Failure<UserDto>(result.Errors);
```

### The result types

`Result` and `Result<TValue>` are `readonly struct`s: a success allocates nothing, a failure only its error array. Each
is a C# 15 union (a custom union type: `[Union]`, matched through its `TryGetValue` members, so a value-type success is
never boxed) with two cases:

| Type | Cases |
|---|---|
| `Result` | `Success` (an empty struct), `Failure` |
| `Result<TValue>` | `TValue`, `Failure` |
| `Outcome<TValue, TError>` | `TValue`, `TError`, `Failure` |

`Failure` is a struct over the error array (`ImmutableArray<Error> Errors`): at least one error, never `null`, never
`Error.None`, in the order they were found (validation and `Combine` collect them all, de-duplicated). Two failures are
equal when they hold the same errors in the same order. A failure is never a single `Error`: a validation failure has
every broken rule.

`IsSuccess`, `IsFailure`, `Value` (throws on a failure) and `Errors` (empty on a success) are members of the struct, as
they were of the 5.x class, and so is every extension (`Map`, `Bind`, `Tap`, `Ensure`, `Match`, `TryCatch`,
`ToResult`): reading a result by its state still works, and the `switch` below is an option, not a requirement.

**`default` is a failure.** `default(Result)`, `default(Result<T>)` and `default(Outcome<T, TError>)` (a field nobody
set, `default` in generic code) are failures with `Error.Uninitialized` (code `Error.Uninitialized`), never a success:
a result nobody made can't pass. `default(Failure)` reads as that error too.

A `Result<TValue>` converts to a `Result` (the same failure, or a success without the value), and an `Outcome` to a
`Result<TValue>` (its typed error becomes a failure with it). A `Result<T>` is no longer a `Result` (no base class):
code taking any result takes an `IResultState` or a generic `TResult : IResultState<TResult>`.

### Returning without a cast

A method returning a result returns a value or why it failed, directly:

| Returned | `Result` | `Result<TValue>` | `Outcome<TValue, TError>` |
|---|---|---|---|
| the value (`return user;`; `null` is a failure with `Error.NullValue`) | | success | success |
| a `TError` (`return new NameTaken(name);`) | | | the typed error case |
| an `Error` (`return DomainErrors.User.NotFound;`) | failure | failure | the typed error case when it is a `TError`, else failure |
| an `Error[]` | failure | failure | failure |
| an `ImmutableArray<Error>` (`return other.Errors;`) | failure | failure | failure |
| a `Failure` | failure | failure | failure |
| `default(Success)` | success | | |

Each is an implicit conversion declared on the result type itself, because C# applies only one user-defined
conversion: an `Error` reaching a `Result<T>` through a `Failure` would need a cast. `Result.Success()`,
`Result.Failure(...)`, `Result.Create(...)` and the other factories still work.

```csharp
public async Task<Result<UserDto>> Handle(GetUserQuery query, CancellationToken cancellationToken)
{
    var user = await users.GetByIdAsync(query.Id, cancellationToken);
    if (user is null)
        return DomainErrors.User.NotFound(query.Id);   // an Error

    var profile = await profiles.GetAsync(user, cancellationToken);
    if (profile.IsFailure)
        return profile.Errors;                         // another result's errors

    return new UserDto(user, profile.Value);           // the value
}
```

### Matching with switch

A `switch` expression over a result names its cases; leaving one out is a compile error (CS8509, an error under
`TreatWarningsAsErrors`):

```csharp
IResult answer = result switch
{
    UserDto user => Results.Ok(user),
    Failure failure => failure.ToProblemDetails(),       // Web package
};

string text = plain switch
{
    Success => "done",
    Failure { Errors: [var first, ..] } => first.Message,
};
```

Only a `switch` expression is checked for exhaustiveness; an `if (result.IsFailure)` chain or a `switch` statement is
not. Moving to `switch` is voluntary, one handler at a time; no analyzer asks for it. A success may hold `null`
(`Result.Success<string?>(null)`), which the `TValue value` pattern doesn't match: in generic code the compiler asks for
a `null` arm (CS8655). Property patterns (`result is { IsSuccess: true }`) read the result's own members, as before.

### A typed failure: Outcome

`Outcome<TValue, TError>` is for a use case whose own failure its callers must handle by name. `TError` is a class
derived from `Error`, so it has its code, message and `ErrorType`:

```csharp
public sealed class NameTaken(string name)
    : Error("Product.NameTaken", $"The name {name} is taken.", ErrorType.Conflict);

public async Task<Outcome<ProductDto, NameTaken>> Handle(RenameProductCommand command, CancellationToken cancellationToken)
{
    if (await products.NameExistsAsync(command.Name, cancellationToken))
        return new NameTaken(command.Name);    // the typed error case
    ...
    return new ProductDto(product);            // the value
}

var answer = outcome switch
{
    ProductDto product => ...,
    NameTaken taken => ...,                    // the use case's own failure
    Failure failure => ...,                    // anything else: validation, persistence, a behavior's answer
};
```

It is a mediator response like any result (every pipeline behavior takes it: they answer with the `Failure` case).
Its `Errors` holds the typed error alone on that case. `Map`, `Bind` (to another `Outcome` with the same `TError`),
`Tap` and `Match` (one function per case), sync and async and on a `Task<Outcome<...>>`, pass the typed error and the
failure on as their own cases. The Web package answers it with `ToProblemDetails`, by the typed error's `ErrorType`.
`TError` must be a class of its own: with `Outcome<T, Error>` a returned `Error` matches two conversions. For more
than one typed error, a service declares its own union implementing `IResultState<TSelf>`.

### Code generic over results

Generic code constrains to `IResultState<TResult>` and makes a failure with the type's static `FromFailure`:

```csharp
internal sealed class AuditBehavior<TRequest, TResponse>(...)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : IResultState<TResponse>
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (!allowed)
            return TResponse.FromFailure(new Failure(Error.Forbidden("Audit.Refused", "...")));

        var response = await next(ct);
        if (response.IsFailure)
            log.Failed(response.Errors);
        return response;
    }
}
```

The call is a constrained call: no boxing, no reflection. `ResultFactory.Failure<TResult>(errors)` does the same and
stays through 6.x. Code that only reads the state takes `IResultState`.

A behavior for the requests answering one value type (every request answering a `Result<Envelope>`) constrains to
`IResultState<TResponse, Envelope>`, which `Result<TValue>` and `Outcome<TValue, TError>` implement: it reads
`response.Value` typed, answers `TResponse.FromValue(envelope)`, and turns a `Result<Envelope>` it made into its
response with `ResultFactory.From<TResponse, Envelope>(result)`. Keep both type parameters: the container registers a
behavior as an open `IPipelineBehavior<,>` and leaves it out for a request whose response doesn't fit the constraint;
a behavior closed on the response (`IPipelineBehavior<TRequest, Result<Envelope>>`, one type parameter) can't be
registered that way.

### Results in JSON

A result is written as it was by 5.x, byte for byte: `{ "value"?, "isSuccess", "isFailure", "errors": [ { "code",
"message", "type" } ] }`, names through the serializer's naming policy, `value` only on a success, `type` as a number.
A 5.x service and a 6.x one read each other's results on the message bus, in the saga outbox, the cache and the
idempotency records. Reading checks the rules (a failure needs an error), and accepts the names as written or through
the naming policy. An `Outcome` is written as the `Result<TValue>` it converts to; read back, its typed error is the
`Failure` case holding that error (the wire carries no error class).

### Combining results

```csharp
Result<UserDto> user = GetUser(userId);
Result<List<OrderDto>> orders = GetOrders(userId);

Result<UserProfileDto> profile = Result.Combine(user, orders)
    .Map(tuple => new UserProfileDto(tuple.Item1, tuple.Item2));
```

### Functional chaining

```csharp
Result<UserProfileDto> profile = Result.Combine(user, orders)
    .Map(tuple => new UserProfileDto(tuple.Item1, tuple.Item2))
    .Ensure(
        value => value.Orders.Count > 0,
        Error.Validation("Profile.EmptyOrders", "Orders cannot be empty."))
    .Tap(value => audit.Log("profile-created", value.User.Id));
```

### Logging an exception once

An exception on its way out of a request passes several places that log it: the mediator's behaviors, then the Web
package's exception handler. They follow one convention, so it is logged at `Error`, with its stack, once: the first
to see it claims it, which marks it in `Exception.Data` under `LoggedExceptions.DataKey`
(`"Resrcify.SharedKernel.Logged"`, set to `true`); the others find the mark and log a `Debug` line without the stack.
Code of a service's own that logs and rethrows can join in:

```csharp
catch (Exception exception)
{
    if (LoggedExceptions.Claim(exception))
        logger.LogError(exception, "Importing {File} failed", file);
    else
        logger.LogDebug("Importing {File} failed: {Exception}", file, exception.GetType().Name);
    throw;
}
```

An exception whose `Data` is read-only can't be marked: everyone logs it at `Error`, as before.

### Transient failures

`TransientFailures.IsTransient(exception)` is the rule every package judges an exception by (the outbox's tries, the
level the mediator's behaviors, the jobs and the message bus log it at): the exception or any of its causes
(`InnerException`, every one of an `AggregateException`'s) is a `TransientFailureException`, a `TimeoutException`, an
`OperationCanceledException` (a handler's own: the callers rule out their shutdown first), a `DbException` with
`IsTransient`, or an `HttpRequestException` without a status or with a transient one (`ErrorTypes.FromHttpStatus`:
408, 429, 5xx). Packages and services add to it with an `ITransientFailureRule` (Abstractions,
`services.AddTransientFailureRule(...)`); the `ITransientFailureClassifier` in the container ORs them.

A domain event handler (or a job) that gets a failed result it can't return throws it when another try may pass:

```csharp
var product = await catalogue.GetProductAsync(productId, cancellationToken)
    .ThrowIfTransient();   // the catalogue is unreachable: the outbox tries the event again later, logged at Warning
if (product.IsFailure)
    return;                // a definite answer (no such product): nothing to retry
```

`ThrowIfTransient()` (on `Result`, `Result<T>`, `Task<Result>` and `Task<Result<T>>`) throws a
`TransientFailureException` holding the result's errors when any of them is transient (`Error.IsTransient()`), and
returns the result otherwise. The exception's `Errors` travel: the message bus shows them as the reason a message
failed, a rate-limited queue answers its requester with them, and the Web package's exception handler answers a request
with their problem details.

## Common issues

- If `.Value` throws, check `IsSuccess` first.
- If combined results lose detail, ensure source errors use meaningful codes/messages.
- If async chains are hard to read, split into intermediate `Result<T>` values for clarity.

## Sample project

See `samples/Resrcify.SharedKernel.WebApiExample` for end-to-end usage with messaging, repository, and web layers.