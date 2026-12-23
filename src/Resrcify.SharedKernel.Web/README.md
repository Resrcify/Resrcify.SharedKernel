# Resrcify.SharedKernel.Web

`Resrcify.SharedKernel.Web` provides helpers for converting `Result`/`Result<T>` outcomes into HTTP responses and standardized problem details.

## Table of Contents

- [Resrcify.SharedKernel.Web](#resrcifysharedkernelweb)
  - [Table of Contents](#table-of-contents)
  - [What you get](#what-you-get)
  - [Prerequisites](#prerequisites)
  - [Install](#install)
    - [Option A: Project reference](#option-a-project-reference)
    - [Option B: NuGet package](#option-b-nuget-package)
  - [Quick Start](#quick-start)
  - [Usage guide](#usage-guide)
    - [Convert result to problem details](#convert-result-to-problem-details)
    - [Use Match in controllers](#use-match-in-controllers)
    - [Functional endpoint flow](#functional-endpoint-flow)
    - [Endpoints for a mediator request](#endpoints-for-a-mediator-request)
    - [Running a job now: MapJobRuns](#running-a-job-now-mapjobruns)
    - [The service JSON: AddServiceJson](#the-service-json-addservicejson)
    - [Idempotency keys](#idempotency-keys)
    - [Read an HTTP response as a result](#read-an-http-response-as-a-result)
    - [Unhandled exceptions: the same problem details](#unhandled-exceptions-the-same-problem-details)
    - [Answering as the binder does: RequestErrors](#answering-as-the-binder-does-requesterrors)
    - [Health endpoints](#health-endpoints)
    - [The message bus' error queue](#the-message-bus-error-queue)
    - [The outbox](#the-outbox)
    - [Calling another service: resilience keyed on ErrorType](#calling-another-service-resilience-keyed-on-errortype)
    - [Signing callers in: AddJwtBearerAuthentication](#signing-callers-in-addjwtbearerauthentication)
    - [Who may call an endpoint: AddEndpointPermissions](#who-may-call-an-endpoint-addendpointpermissions)
    - [Calling a protected API as the service account](#calling-a-protected-api-as-the-service-account)
    - [API versioning and the OpenAPI documents](#api-versioning-and-the-openapi-documents)
    - [The CORS policy](#the-cors-policy)
    - [Modules](#modules)
  - [Common issues](#common-issues)
  - [Sample project](#sample-project)

## What you get

- `ApiController` base type in `Primitives/`.
- Result-to-HTTP conversion extensions in `Extensions/`.
- `MapGetRequest` / `MapPostRequest` / `MapPutRequest` / `MapPatchRequest` / `MapDeleteRequest`: a Minimal-API endpoint
  that sends the mediator request its delegate returns and answers with its result, with its OpenAPI responses.
- `IdempotencyHeaders`: the `Idempotency-Key` header for the mediator's idempotent requests, and the
  `Idempotency-Replayed` mark the request endpoints put on a replayed answer.
- Consistent mapping from `ErrorType` to HTTP problem responses.
- `AddResultProblemDetails()`: unhandled exceptions answered with the same problem details as a failed result, and a
  minimal-API parameter that fails to bind with a 400 naming it, in every environment (with
  `app.UseServiceDefaults()`, Observability, or `app.UseExceptionHandler()`).
- `MapHealthEndpoints()`: `/health`, `/health/ready` and `/health/live`, anonymous, with a JSON response writer.
- `MapErrorQueueAdministration()`: the message bus' error queue under `/admin/error-queue` (show, delete, move back).
- `MapSagaAdministration()`: the service's sagas under `/admin/sagas` (`ISagaAdministration`, from the sagas
  package's `AddSagas`): `GET /` (`saga`, `state`, `idleMinutes`, `includeFinished`, `take`), `GET /{id}`,
  `POST /{id}/stop` and `POST /{id}/resume` (`{ "reason": "…" }`; 400, 404 or 409 when refused). Authenticated, like
  the others.
- `MapOutboxAdministration<TContext>()`: a DbContext's outbox under `/admin/outbox` (what waits and what gave up,
  try again, delete).
- `AddResultResilience()`: retries, timeouts and a circuit breaker for an `HttpClient`, retrying what the result
  pattern calls transient.
- `AddJwtBearerAuthentication(configuration)`: signs callers in by the access tokens of an OpenID Connect sign-in service.
- `AddEndpointPermissions(configuration)`, `RequirePermission("orders.read")` and `[RequirePermission(...)]`: each
  endpoint names the permission it needs or is open, one that says neither is refused, and a service with callers that
  send no login yet can count them first.
- `GetEndpointAccessAsync()`: who may call each endpoint, for ArchitectureTesting's `ConventionalEndpointAccessTests`.
- `MapJobRuns<TRequest, TJob>(route, request => request.Job, jobs => jobs.Add<TCommand>(JobType.Name))`: a POST endpoint
  that runs a background job's command now, the job named by the service's own enum.
- `AddServiceJson()`: the endpoints' JSON every service uses, with a hook for its own converters.
- `RequestErrors.InvalidParameter(name)` and `HttpResponseMessageExtensions.CreateJsonOptions()`: the binder's error
  for a value that isn't valid, and the options `ToResultAsync` reads with, to build on.
- `AddServiceAccountTokens(configuration)` + `AddServiceAccountToken()`: calls to another service's protected API as
  this service's own account at the sign-in service (OAuth 2.0 client credentials).
- `IWebAppModule`, `builder.AddModules(...)`, `endpoints.MapModules()`: an app as a list of modules (see
  [Modules](#modules)).

## Prerequisites

- .NET 11 SDK.
- ASP.NET Core dependencies in the consuming application.
- `Resrcify.SharedKernel.Results` and `Resrcify.SharedKernel.Mediator` referenced by the consuming application.

## Install

### Option A: Project reference

```xml
<ProjectReference Include="..\path\to\Resrcify.SharedKernel.Web.csproj" />
```

### Option B: NuGet package

```xml
<PackageReference Include="Resrcify.SharedKernel.Web" Version="<latest>" />
```

CLI:

```powershell
dotnet add package Resrcify.SharedKernel.Web
```

## Quick Start

```csharp
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;

services.Configure<JsonOptions>(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
```

## Usage guide

### Convert result to problem details

```csharp
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;

Result result = await SomeOperationAsync();

if (result.IsFailure)
{
    return result.ToProblemDetails();
}

return Results.Ok();
```

`ToProblemDetails` takes every shape a failure comes in, one overload each: a `Result`, a `Result<T>` or an
`Outcome<T, TError>` (any `IResultState`), a `Failure`, the errors (`ImmutableArray<Error>`) and a single `Error` (an
outcome's typed error). The status is the dominant `ErrorType` of all the errors, and every error is listed under
`errors`, whatever the shape.

### Use Match in controllers

```csharp
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Primitives;

[Route("api/company")]
public sealed class CompanyController(
    ISender sender)
    : ApiController(sender)
{
    [HttpGet("{id:guid}")]
    public async Task<IResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        Result<CompanyDto> result = await Sender.Send(new GetCompanyByIdQuery(id), cancellationToken);

        return result.Match(
            onSuccess: Results.Ok,
            onFailure: HttpResultExtensions.ToProblemDetails);
    }
}
```

### Functional endpoint flow

```csharp
return await Result
    .Create(new GetCompanyByIdQuery(id))
    .Bind(request => Sender.Send(request, cancellationToken))
    .Match(
        onSuccess: Results.Ok,
        onFailure: HttpResultExtensions.ToProblemDetails);
```

`Match` hands a failure over as its errors (`ImmutableArray<Error>`), in this package's `Match` on a
`Task<Result<T>>` as in the Results package's; a lambda (`failure => HttpResultExtensions.ToProblemDetails(failure)`)
works as the method group does. The `Task<Result>` form (no value) hands over the `Result`. An `Outcome<T, TError>`
answers one function per case:

```csharp
return await sender.Send(new RenameShardCommand(id, name), cancellationToken)   // Task<Outcome<ShardDto, NameTaken>>
    .Match(
        Results.Ok,
        HttpResultExtensions.ToProblemDetails,    // the typed error: 409 when NameTaken is a Conflict
        HttpResultExtensions.ToProblemDetails);   // any other failure: validation, persistence, ...
```

### Endpoints for a mediator request

The flow above is the body of most endpoints. `MapGetRequest`, `MapPostRequest`, `MapPutRequest`, `MapPatchRequest`,
`MapDeleteRequest` and `MapRequest(pattern, methods, ...)` write it for you. The delegate is an ordinary Minimal-API
handler that returns the request: its parameters bind as usual (route values, query string, headers, body,
`[AsParameters]`, services, `HttpContext`, a `CancellationToken`), and it may be async. The endpoint sends the request
through `ISender` and answers:

| The request is answered with | Success | Failure |
|---|---|---|
| `Result<T>` (`IQuery<T>`, `ICachingQuery<T>`, `ICommand<T>`, `ITransactionCommand<T>`, …) | 200 with the value | problem details |
| `Result` (`ICommand`, `ITransactionCommand`, …) | 204 | problem details |

Any request answered with a `Result` works, a type of your own implementing `IRequest<Result>` or
`IRequest<Result<T>>` too, and it goes through the mediator's whole pipeline (validation, caching, transactions). A
delegate returning anything else fails when the endpoint is mapped, not when it is called.

```csharp
app.MapPostRequest(ApiEndpoints.Shards.AddShardMember,
        (Guid shardId, long allyCode, AddShardMemberBody body) => new AddShardMemberCommand(shardId, allyCode, body.Emoji))
    .WithName("Shards.AddShardMember")
    .WithTags(ApiEndpoints.Shards.Tag)
    .WithApiVersionSet(ApiVersioning.VersionSet)
    .HasApiVersion(new ApiVersion(1, 0));

app.MapGetRequest(ApiEndpoints.Shards.GetShard, (Guid shardId) => new GetShardByIdQuery(shardId));
app.MapPostRequest(ApiEndpoints.Shards.Search, (SearchBody body) => new SearchShardsQuery(body.Name));   // a query by POST
app.MapGetRequest(ApiEndpoints.Shards.GetAll, () => new GetAllActiveShardsQuery());
```

**Other answers.** `onSuccess` replaces 200/204: a delegate taking the value (or nothing) and returning an `IResult`. A
`TypedResults` type describes itself for OpenAPI:

```csharp
app.MapPostRequest(ApiEndpoints.Shards.Create, (CreateShardBody body) => new CreateShardCommand(body.Name),
    onSuccess: (ShardDto shard) => TypedResults.Created($"/shards/{shard.Id}", shard));          // 201
app.MapPostRequest(ApiEndpoints.Jobs.Run, (string job) => new RunJobCommand(job),
    onSuccess: () => TypedResults.Accepted("/jobs"));                                           // 202
app.MapGetRequest(ApiEndpoints.Shards.GetShard, (Guid shardId) => new GetShardByIdQuery(shardId),
    onSuccess: (GetShardByIdResponse response) => TypedResults.Ok(response.Shard));              // part of the result
```

`onFailure` replaces problem details for one endpoint; for the whole app, configure `RequestEndpointOptions`:
`services.Configure<RequestEndpointOptions>(options => options.OnFailure = ...)`. Its `ProblemStatusCodes` (400, 404,
409 and 500) are the problems every endpoint declares for OpenAPI; add an endpoint's own with `ProducesProblem`.

The endpoints return the `RouteHandlerBuilder`, so naming, tags, authorization and the API version chain as usual, and
they work in route groups. A filter added to an endpoint runs inside it and may answer instead (a validation filter's
problem, say). The request itself is never described as a response.

### Running a job now: MapJobRuns

One POST endpoint runs a background job's command now, the job named by the service's own enum in its own request body,
and answers once it has finished: for operations, and for end-to-end tests that can't wait for a schedule. It sends the
command the scheduled job sends, so the run goes through the same pipeline (its non-concurrent lock included).

```csharp
[JsonConverter(typeof(JsonStringEnumConverter<JobType>))]
public enum JobType { UpdateGuilds, Payouts, PurgeOld, CountGuilds }

public sealed record RunJobRequest(JobType Job, DateTime? At = null);

app.MapJobRuns<RunJobRequest, JobType>("api/Jobs/run", request => request.Job, jobs => jobs
        .Add<UpdateGuildsCommand>(JobType.UpdateGuilds)
        .Add(JobType.Payouts, request => new ProcessPayoutsCommand(request.At))       // from the body
        .Add(JobType.PurgeOld, (_, services) => new PurgeOlderThanCommand(
            services.GetRequiredService<TimeProvider>().GetUtcNow()))                // from the request's services
        .Add<CountGuildsCommand, Result<int>>(JobType.CountGuilds))
    .WithName("Jobs.RunJob")
    .WithApiVersionSet(ApiVersioning.VersionSet)
    .HasApiVersion(new ApiVersion(1, 0))
    .RequireAuthorization(policy => policy.RequireRole("Admin"));
```

The body is the service's request (`{ "job": "UpdateGuilds" }`). A command that succeeded answers 204, one that failed
its problem details (`RequestEndpointOptions.OnFailure`). A name that isn't one of the enum's fails the body's binding,
400 as on any endpoint; a number the enum doesn't define answers 404 `Jobs.UnknownJob`. The endpoint declares nothing of
its own for OpenAPI: its document is that of a hand-written `MapPost` with the same body (the service's request and enum
schemas), and the service chains the name, tags, a description or `Produces` it wants. A job added twice, or an enum
value without a command, is refused when the endpoint is mapped.

### The service JSON: AddServiceJson

```csharp
services.AddServiceJson();                                                        // what every service reads and writes
services.AddServiceJson(json => json.Converters.Add(new JsonStringEnumConverter())); // and what this one adds
```

The minimal-API endpoints' `JsonOptions`: camelCase names, read in any case; numbers also from strings and the named
floating-point values (`"NaN"`, `"Infinity"`); trailing commas allowed. The hook runs after, on the same options.
`ServiceJson.Configure(options)` sets the same on any other `JsonSerializerOptions` (a client's, a contract's).

### Idempotency keys

Idempotency is the mediator's (`IIdempotentRequest`, see the Mediator package): it works however a request arrives.
Over HTTP, the endpoint passes the client's `Idempotency-Key` header to the request, and a repeat is answered with the
first result: the same 200/201/204, marked `Idempotency-Replayed: true` by the request endpoints.

```csharp
public sealed record CreateShardCommand(string Name) : ICommand<ShardDto>, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string? IdempotencyScope { get; init; }   // whose keys: the user's ID
}

app.MapPostRequest(ApiEndpoints.Shards.Create,
    (CreateShardBody body, [FromHeader(Name = IdempotencyHeaders.Key)] string? key, ClaimsPrincipal user) =>
        new CreateShardCommand(body.Name) { IdempotencyKey = key, IdempotencyScope = user.GetUserId().Value.ToString() },
    onSuccess: (ShardDto shard) => TypedResults.Created($"/shards/{shard.Id}", shard));
```

A repeat while the first is still handled is answered 409, a key used for a different request 422, and a blank or too
long key 400. An endpoint of your own marks a replay with `IdempotencyHeaders.MarkIfReplayed(httpContext, request)`
after sending. A key the endpoint must have is a validation rule on the request (`RuleFor(c => c.IdempotencyKey).NotEmpty()`).

### Read an HTTP response as a result

`HttpResponseMessageExtensions.ToResultAsync` reads a response from another service:

```csharp
using var response = await httpClient.GetAsync($"players/{id}", cancellationToken);
Result<PlayerDto> player = await response.ToResultAsync<PlayerDto>(cancellationToken: cancellationToken);
```

- A success body is deserialized; a 204 or a `null` body gives `Http.EmptyContent`, a body that isn't JSON gives
  `Http.UnreadableContent`.
- A failure gives the errors in its problem details, or one `Http.<status>` error of the status's type when the body
  isn't problem details (an HTML page from a proxy, an empty body).

`ToResultAsync` reads the body with the options given, else its own: `HttpResponseMessageExtensions.CreateJsonOptions()`
returns a new copy of those (camelCase read in any case, numbers from strings, trailing commas, enums by name or
number, an `ErrorType` this version doesn't know read as `Failure`), for a client that reads with options of its own
to start from; a converter it inserts first wins over the enum converter:

```csharp
var json = HttpResponseMessageExtensions.CreateJsonOptions();
json.Converters.Insert(0, new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));   // this upstream's enum names
var player = await response.ToResultAsync<PlayerDto>(json, cancellationToken);
```

The two directions live in two classes: `HttpResultExtensions` (`ToProblemDetails`, `Match`: a result to an HTTP
response) and `HttpResponseMessageExtensions` (`ToResultAsync`: an HTTP response to a result). Neither clashes with
`Resrcify.SharedKernel.Results.Primitives.ResultExtensions`, so endpoint files need no alias; a method group is
`HttpResultExtensions.ToProblemDetails`.

### Unhandled exceptions: the same problem details

```csharp
builder.Services.AddResultProblemDetails();
// ...
app.UseServiceDefaults();   // Observability: the request logging, then UseExceptionHandler()
```

`app.UseServiceDefaults()` (Resrcify.SharedKernel.Observability) starts the pipeline with the request logging and
then `UseExceptionHandler()`, the order they need: the request's line logs the status the handler answered and the
stack is logged once, by the handler. A service without the Observability package, or one that must put something of
its own between the two, calls `app.UseExceptionHandler()` itself, early in the pipeline, after
`app.UseServiceRequestLogging()` when it has it:

```csharp
app.UseServiceRequestLogging();
app.UseExceptionHandler();
```

An exception no handler caught is answered like a failed result (`ToProblemDetails`): a 500 problem details whose
`errors` hold one `Failure` error coded `Unhandled` (`ErrorCodes.Request.Unhandled`), so a caller's
`ToResultAsync` reads it back as that error. Outside Development the message is only "An unexpected error occurred.";
in Development the error's message is the exception's type and message and the problem's `detail` the whole exception
(`options.IncludeExceptionDetails` decides either way). The exception is logged once, at `Error` (the exception
handler middleware logs nothing more for an exception a handler handled), following Results' `LoggedExceptions`
convention: when the mediator's behaviors logged it already on its way out, the handler logs a `Debug` line without the
stack instead, and answers the same 500. A request the client aborted (an `OperationCanceledException` or `IOException`
once `RequestAborted` fired) never reaches the handler: `UseExceptionHandler()` answers it with a 499 itself, logged at
`Debug`, not as an error. A
`TransientFailureException` (Results; itself or among the causes) holding errors is answered as the failed result it
stands for, with problem details of its `Errors` (a 502 for an upstream's failure, a 504 for a timeout ...), logged at
`Warning`, once.

Any other exception the container's `ITransientFailureClassifier` (Abstractions) calls transient is answered 503, with a
`Retry-After` (`options.TransientFailureRetryAfter`, 1 second by default, in whole seconds rounded up) and problem
details whose `errors` hold one `Failure` error coded `Unavailable` (`ErrorCodes.Request.Unavailable`), logged at
`Warning`, once (a `Debug` line when a mediator behavior logged it already). It is the classifier the outbox, the jobs
and the mediator's behaviors judge by: a transient database failure (`DbException.IsTransient`, e.g. a dropped
connection), a timeout or a handler's own cancellation, an HTTP call without an answer or with a 408, 429 or 5xx, a
`TransientFailureException` without errors, and whatever a registered `ITransientFailureRule` adds.
`AddResultProblemDetails()` registers the default classifier unless the service registered one. A caller's
`ToResultAsync` reads the answer back as a transient failure, and the resilience preset of a client retries a 503 after
its `Retry-After`. Any other exception stays the 500 above.

A request ASP.NET Core couldn't bind (its `BadHttpRequestException`: a required query, route, header or body value left
out, a value that doesn't parse, such as `/shards/abc` for a `Guid id`, a body that isn't valid JSON) isn't a fault of
the service: it is answered with the exception's status (400, or 413, 415 ...) and problem details whose `errors` hold
one `Validation` error coded with the parameter's name (`ErrorCodes.Request.Binding`, `Request`, when
the exception names none), logged at `Debug`:

```json
{ "status": 400, "title": "Bad Request", "errors": [ { "code": "page",
  "message": "The required parameter \"page\" was not provided from query string." } ] }
```

The message names the parameter only, never its type or the value sent; in Development (`IncludeExceptionDetails`)
the problem's `detail` holds ASP.NET Core's own message. Minimal APIs throw the exception only when
`RouteHandlerOptions.ThrowOnBadRequest` is on, which ASP.NET Core does in Development only (elsewhere an empty 400),
so `AddResultProblemDetails()` turns it on in every environment. To keep ASP.NET Core's default, set
`options.ProblemDetailsForBindingFailures = false` (a `BadHttpRequestException` that reaches the handler is still
answered as above). A service's own handler for it (Oracle's `BadRequestExceptionHandler`) and its
`ThrowOnBadRequest = true` can go.

It replaces `builder.Services.AddProblemDetails()` (it registers it); keep `app.UseExceptionHandler()`, or
`app.UseServiceDefaults()`, which adds it.

### Answering as the binder does: RequestErrors

A parameter ASP.NET Core fails to bind is answered with a 400 naming it (`AddResultProblemDetails`). An endpoint filter
that checks a value itself answers the same with `RequestErrors.InvalidParameter(name)`: a `Validation` error coded
with the parameter's name, its message `The value of parameter "<name>" is not valid.`

```csharp
.AddEndpointFilter(static async (context, next) =>
    Guid.TryParse(context.GetArgument<string?>(0), out _)
        ? await next(context)
        : Result.Failure(RequestErrors.InvalidParameter("warId")).ToProblemDetails())
```

### Health endpoints

```csharp
builder.Services.AddHealthChecks()
    .AddPostgres<ShardDbContext>()          // UnitOfWork.Postgres: ready by default
    .AddMessageBus()                        // MessageBus: ready by default
    .AddOutbox<ShardDbContext>()            // UnitOfWork: ready by default (Degraded on a backlog)
    .AddQuartzJobs()                        // UnitOfWork: live by default
    .AddCheck<UpstreamHealthCheck>("upstream", tags: [HealthTags.Ready]);
// ...
app.MapHealthEndpoints();
```

`HealthTags` (`Ready`, `Live`) lives in Resrcify.SharedKernel.Abstractions (`Resrcify.SharedKernel.Abstractions.Health`),
so every package's checks share it: given no tags, SharedKernel's checks take `HealthTags.Ready` (`AddPostgres`,
`AddMessageBus`, `AddOutbox`) or `HealthTags.Live` (`AddQuartzJobs`); pass `tags: []` for none.

| Path | Runs | |
|---|---|---|
| `/health` | every check | |
| `/health/ready` | the checks tagged `HealthTags.Ready` (`"ready"`) | the readiness probe |
| `/health/live` | the checks tagged `HealthTags.Live` (`"live"`) | the liveness probe: Healthy without any |

All three are anonymous and answer 200 when Healthy or Degraded, 503 when Unhealthy, with `HealthResponseWriter`'s
JSON: `status`, `duration`, and per check (`checks`) its `status`, `description`, `duration`, `data`, `error` (the
exception's message) and `tags`. The paths can be changed (`app.MapHealthEndpoints(paths => paths.LivePath = ...)`),
and the returned builder adds conventions to all three. It needs no `AspNetCore.HealthChecks.UI.Client`.

Before (each service):

```csharp
app.MapHealthChecks("health", new HealthCheckOptions { ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse }).AllowAnonymous();
app.MapHealthChecks("health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready"), ResponseWriter = ... }).AllowAnonymous();
app.MapHealthChecks("health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = ... }).AllowAnonymous();
```

After: `app.MapHealthEndpoints();`. A service whose liveness ran no check (`Predicate = _ => false`) gets the same
answer as long as no check is tagged `live`. The JSON's shape is this package's (`checks`, `duration`, `error`), not
HealthChecks.UI's (`entries`, `totalDuration`, `exception`): a probe reads only the status code.

### The message bus' error queue

```csharp
app.MapErrorQueueAdministration()                       // under /admin/error-queue
    .RequireAuthorization(policy => policy.RequireRole("Admin"));
```

| Endpoint | |
|---|---|
| `GET /?take=100` | the first messages, oldest first (1 to 1000), with why each failed, and how many there are |
| `DELETE /messages/{id}` | deletes a message: 204, or 404 |
| `DELETE /?type=` | deletes every message, or every one of the type: `{ "deleted": n }` |
| `POST /messages/{id}/retry` | moves a message back to the queue it failed on: 204, 404, or 409 when it can't be moved |
| `POST /retry?type=` | moves every message, or every one of the type, back: `{ "retried": n }` |

They answer through `IErrorQueue` (registered by the MessageBus package's `AddMessageBus`; see its README), and require
an authenticated caller; add the admin policy, or `RequirePermission(...)`, on the group returned. Messages hold event
content: never open these to everyone.

### The outbox

So an operator never needs hand-written SQL to see what is stuck in a DbContext's outbox or to try it again:

```csharp
app.MapOutboxAdministration<AppDbContext>()             // under /admin/outbox
    .RequireAuthorization(policy => policy.RequireRole("Admin"));
```

| Endpoint | |
|---|---|
| `GET /` | messages waiting, retrying and given up, in all and per event type (with its lane) |
| `GET /given-up?type=&take=` | the messages that gave up, most recent first (50 by default, 1 to 500) |
| `GET /messages/{id}` | a message with its content, where it stands and its last error; 404 |
| `POST /messages/{id}/retry` | tries a message that gave up again: 204, or 404 when it didn't give up |
| `POST /given-up/retry?type=` | tries every message that gave up, or every one of the type, again: `{ "retried": n }` |
| `DELETE /messages/{id}` | deletes a message that gave up, for good: 204, or 404 when it didn't give up |
| `DELETE /given-up?type=` | deletes every message that gave up, or every one of the type: `{ "deleted": n }` |

They answer through `IOutboxAdministration<AppDbContext>` (Abstractions), which the UnitOfWork package registers with
the outbox (`AddOutboxProcessing`, `AddProcessOutboxMessagesJob`, `AddOutboxLanes`): this package doesn't reference
UnitOfWork. A retried message starts from its first try, keeps its last error until the next one, and the outbox is
woken so it is handled at once; a deleted one's event is never handled. Only messages that gave up are tried again or
deleted. The endpoints are named `Outbox.<context>.<operation>` (`Outbox.AppDbContext.Summary`, ...), require an
authenticated caller (add the admin policy, or `RequirePermission(...)`, on the group returned), and messages hold event
content: never open these to everyone.

### Calling another service: resilience keyed on ErrorType

```csharp
services
    .AddHttpClient<ISwgohApiClient, SwgohApiClient>(client => client.BaseAddress = new Uri(url))
    .AddResultResilience(resilience => resilience.AlsoRetry.Add(StatusCodes.Status404NotFound));
```

Built on Microsoft.Extensions.Http.Resilience (Polly 8), which comes with the package. Outermost to
innermost: the answer for a timeout or an open circuit, the total timeout (30 s), the retries, the circuit breaker,
the attempt timeout (10 s).

- **What is retried** (`Retries`, a `RetrySchedule`: 4 attempts by default, the first included, 1 s doubling to at
  most 30 s, with jitter; `MaxAttempts = 1` turns retrying off): a response whose
  status `ToResultAsync` reads as a transient `ErrorType` (`Failure`, `ExternalFailure`, `Timeout`, `RateLimit`: a
  5xx, a 408 or a 429), a network error (`HttpRequestException`), an attempt that timed out. Not a 400, 401, 403, 404,
  409 or 422: those are answers. Never the caller's cancellation.
- **`AlsoRetry`** adds statuses (e.g. 404 from an upstream that is still catching up); **`NeverRetry`** removes
  them, and wins over `AlsoRetry`.
- **`RetryOnly`** replaces the rule with a list: only those statuses are retried (network errors and timed-out
  attempts still are), any other is returned at once and doesn't count against the circuit. It can't be combined
  with `AlsoRetry` or `NeverRetry` and holds 400–599 only: the host doesn't start otherwise (see
  [Options, validated when the host starts](#options-validated-when-the-host-starts)).
  `ResultResilienceOptions.SafeToRetryStatuses` (408, 429, 503) is
  the list for a service that retries its own failures, so that its other 5xx are final:

  ```csharp
  // Was: foreach (var status in Enumerable.Range(500, 100).Where(s => s != 503)) resilience.NeverRetry.Add(status);
  client.AddResultResilience(resilience => resilience.RetryOnly = ResultResilienceOptions.SafeToRetryStatuses);
  // More: resilience.RetryOnly = new HashSet<int>(ResultResilienceOptions.SafeToRetryStatuses) { 404 };
  ```

- **`Retry-After`** (a delay or a date) on a retried response is waited instead of the computed delay; one at least
  as long as what is left of `TotalTimeout` isn't waited for, and the caller gets that response (e.g. a 429) at once.
- **The circuit breaker** opens when 10 % of at least 100 calls in 30 s fail transiently (`AlsoRetry` statuses don't
  count), for 5 s; `CircuitBreaker = false` turns it off.
- **Time** is the `TimeProvider` in the container: every delay, timeout and `Retry-After` date runs on a
  `FakeTimeProvider` in tests.
- **HttpClient's own timeout** (`HttpClient.Timeout`, 100 s by default) never ends a call before the pipeline does:
  when it is shorter than `TotalTimeout` plus `ResultResilienceHttpClientBuilderExtensions.HttpClientTimeoutMargin`
  (5 s), it is raised to that, after every other configuration of the client (a `ConfigureHttpClient` before or after
  `AddResultResilience` alike). A longer one the service set, or `Timeout.InfiniteTimeSpan`, is kept. So a hung call
  ends as `ResultResilienceErrors.Timeout`, never as HttpClient's `TaskCanceledException`, whatever `TotalTimeout` is:
  a service no longer keeps its timeouts "inside HttpClient's 100 s", nor sets `HttpClient.Timeout` for them.

#### Options, validated when the host starts

The options are the client's named `ResultResilienceOptions` (named after the client), so a service configures them
in code, from a configuration section, or both, and never reads `IConfiguration` itself:

```csharp
// appsettings.json: "SwgohApiService": { "Resilience": { "AttemptTimeout": "00:01:00", "TotalTimeout": "00:01:35",
//   "CircuitBreaker": false, "Retries": { "MaxAttempts": 4, "FirstDelay": "00:00:01", "MaxDelay": "00:00:04", "Jitter": true } } }
services.AddHttpClient<ISwgohApiClient, SwgohApiClient>()
    .AddResultResilience("SwgohApiService:Resilience", resilience =>
        resilience.RetryOnly = ResultResilienceOptions.SafeToRetryStatuses);
```

The `configure` action runs first (the service's own defaults, in code), then the section is bound
(`BindConfiguration`) when the options are first read: a value the section holds wins (a test's shorter timeouts), one
it leaves out keeps the code's or the default, `Retries`' values one by one too (`Retries:FirstDelay` alone keeps the
attempts). Either way the options are validated when the host starts (`ValidateOnStart`): a
host whose options are unusable doesn't start, with an `OptionsValidationException` naming the client and the problem:
an `AttemptTimeout` longer than `TotalTimeout` (or one that isn't positive), a negative circuit-breaker duration, a
failure ratio outside 0–1, no `Retries`, or a `RetryOnly` combined with `AlsoRetry` / `NeverRetry` or holding a status
outside 400–599. A container used without a host gets that exception when it first builds the pipeline.

Before (Sentinel's `SwgohApiResilienceOptions`): a class of its own with the same properties and production's values,
a `Validate` method keeping `TotalTimeout` under HttpClient's 100 s, `AddOptions<...>().BindConfiguration(...).ValidateOnStart()`,
and `configuration.GetSection(...).Get<...>()` to copy each value into `AddResultResilience`. After: production's
values in the `configure` action, the tests' overrides under the same section (`Retries:FirstDelay` /
`Retries:MaxDelay` for `RetryDelay` / `MaxRetryDelay`), and the one call:

```csharp
client.AddResultResilience("SwgohApiService:Resilience", resilience =>
{
    resilience.Retries = new RetrySchedule(4, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), Jitter: true);
    resilience.AttemptTimeout = TimeSpan.FromSeconds(60);
    resilience.TotalTimeout = TimeSpan.FromSeconds(95);
    resilience.CircuitBreaker = false;
    resilience.RetryOnly = ResultResilienceOptions.SafeToRetryStatuses;
});
```

After the retries the caller gets the last response (`ToResultAsync` turns it into a failure). A timeout (the last
attempt's, or the whole call's), an open circuit or a service that couldn't be reached after the retries is answered in
the service's place, so `ToResultAsync` reads it as a failure like any other, with no try/catch:

| Gave up on | Response | `ToResultAsync`'s error |
|---|---|---|
| a timeout (`TimeoutRejectedException`) | 504, problem details | `ResultResilienceErrors.Timeout` (`Http.ResilienceTimeout`, `Timeout`) |
| an open circuit (`BrokenCircuitException`) | 502, problem details | `ResultResilienceErrors.CircuitOpen` (`Http.CircuitOpen`, `ExternalFailure`) |
| no answer (`HttpRequestException` without a status: refused, reset, a name that doesn't resolve) | 502, problem details | `ResultResilienceErrors.Unreachable(authority, cause)` (`Http.Unreachable`, `ExternalFailure`), e.g. `The service at swgohapi:8080 could not be reached: Connection refused (swgohapi:8080)` |

The made-up response carries the header `Resrcify-Resilience: timeout` / `circuit-open` / `unreachable` (a response
from the service called never does) and the request; `EnsureSuccessStatusCode` throws `HttpRequestException` for it, as
for a real 504. The caller's own cancellation still throws `OperationCanceledException`.
`ThrowTimeoutsAndOpenCircuits = true` throws `TimeoutRejectedException` / `BrokenCircuitException` /
`HttpRequestException` instead, as `AddStandardResilienceHandler` (and 4.0.0) does. A failure while HttpClient reads the
body of an answer it got (a connection reset halfway through a buffered response) still throws an
`HttpRequestException`: it happens after the pipeline returned the response, outside it.

`AddResultResilience` also adds the Web package's `ITransientFailureRule` (Abstractions): Polly's rejections
(`ExecutionRejectedException`: a timeout, a broken or isolated circuit, the rate limiter), when they are thrown, are
transient to the outbox, the mediator's logging and the message bus. The other packages never name Polly's types.

Before (Shard and Tournament):

```csharp
.AddPolicyHandler(HttpPolicyExtensions
    .HandleTransientHttpError()
    .OrResult(msg => msg.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.TooManyRequests)
    .WaitAndRetryAsync(6, retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt))));
```

After: `.AddResultResilience(resilience => resilience.AlsoRetry.Add(404))`, and drop `Microsoft.Extensions.Http.Polly`.
Six retries up to 64 s apart don't fit in the default 30 s total: raise `TotalTimeout` and `Retries.MaxAttempts` to keep that
patience, or take the defaults.

### Signing callers in: AddJwtBearerAuthentication

A caller shows who it is with an access token (a JWT) from a sign-in service: any OpenID Connect provider that signs
with a private key and publishes the public ones (Keycloak, Microsoft Entra ID, Auth0, a server of your own).

```json
{ "Jwt": { "Authority": "https://login.example.com", "Issuer": "https://login.example.com", "Audience": "orders" } }
```

```csharp
services.AddJwtBearerAuthentication(configuration);
services.AddEndpointPermissions(configuration);      // which permission each endpoint needs: the next section
```

The `Jwt` section (`JwtAuthenticationOptions`) is bound and validated at start-up:

| Key | Default | |
|---|---|---|
| `Authority` | required | the sign-in service's address; its discovery document names the signing keys, fetched again when it changes them |
| `Issuer`, `Audience` | required | what a token must say it is from and for (`iss`, `aud`) |
| `Algorithms` | every asymmetric one, `RS256` to `ES512` | what a token may be signed with; naming `none` or a shared-secret one (`HS256`) stops the start |
| `RequireHttpsMetadata` | `true` | whoever can change the keys on their way can sign in as anybody: `false` only over a network you trust |
| `KeysRetryInterval` | 5 s | how long after a failed fetch of the keys the next one waits |

JWT bearer becomes the default scheme, and the issuer, audience, lifetime, signature and algorithm of each token are
checked. The optional `Action<JwtBearerOptions>` runs after, for events or claim mapping.
`Microsoft.AspNetCore.Authentication.JwtBearer` comes with the package.

A sign-in service that is down says nothing about a token. Until its keys were fetched once, a call that needs a login
and brings one is answered `503` with `Retry-After` and `Authorization.KeysUnavailable` (`ExternalFailure`: worth
another try), never `401`; the keys are asked for once however many calls wait, and not again before
`KeysRetryInterval`. The service starts, and answers what needs no login, all the same. Keys fetched once are used on
while the sign-in service is down. A service that sets `JwtBearerOptions.EventsType` replaces the events this rests on
and answers `401` there; events set on `JwtBearerOptions.Events` run beside it.

### Who may call an endpoint: AddEndpointPermissions

Each endpoint names the permission it needs, or says it is open. One that says neither is refused to everybody, so a
forgotten one is a failing call, not a hole:

```csharp
services.AddEndpointPermissions(configuration);

app.MapGet("/orders/{id}", GetOrder).RequirePermission("orders.read");
app.MapPost("/orders", PlaceOrder).RequirePermission("orders.write", "shop.manage");   // any one of them
app.MapGet("/opening-hours", GetOpeningHours).AllowAnonymous();                         // open on purpose
```

```csharp
[RequirePermission("orders.read")]
public sealed class OrdersController : ApiController
{
    [HttpDelete("{id}")]
    [RequirePermission("orders.write")]      // both: orders.read and orders.write
    public Task<IResult> Cancel(Guid id) => ...
}
```

`RequirePermission` on a group holds for each of its endpoints. It is metadata for ASP.NET Core's own authorization, so
it works beside `RequireAuthorization(...)`, roles and policies (all of them must be met), whatever signed the caller
in: a token, a cookie, an API key. `PermissionRequirement` goes into a policy of your own, and an
`AuthorizationHandler<PermissionRequirement>` of your own lets more callers meet it (administrators, say).

**Where the permissions are.** Sign-in services call the claim differently; the `EndpointPermissions` section
(`EndpointPermissionOptions`) names it. A value listed there replaces the default:

```json
{ "EndpointPermissions": { "ClaimTypes": [ "permissions" ] } }
```

| The token says | `ClaimTypes` | |
|---|---|---|
| `"scope": "orders.read orders.write"` | the default | the standard's own (RFC 8693, RFC 9068) |
| `"permissions": ["orders.read", "orders.write"]` | `permissions` | a value each |
| `"roles": ["orders.read"]`, `"scp": "orders.read"` | `roles`, `scp` | both may be listed |
| `"rights": "orders.read orders.write"` | `rights`, and `SpaceSeparatedClaimTypes`: `rights` | several in one value: `scope` and `scp` only, unless listed |

Permissions are compared as they are written, case included, and whole: `orders` doesn't include `orders.read`.

**The administration endpoints of these packages** (`MapErrorQueueAdministration()`, `MapOutboxAdministration<TContext>()`,
`MapSagaAdministration()`) ask for a login only, whoever's it is, and `MapJobRuns(...)` says nothing, so nobody may call
it until it does. Name a permission on each:

```csharp
app.MapErrorQueueAdministration().RequirePermission("shop.manage");
```

**What a caller gets.** The scheme's own answer, with the problem details of a failed result
(`ToResultAsync` reads the error back):

| | Answer | `WWW-Authenticate` | Error |
|---|---|---|---|
| no login | 401 | `Bearer` | `Authorization.NotSignedIn` |
| a token that doesn't pass | 401 | `Bearer error="invalid_token", ...` | `Authorization.InvalidToken` |
| signed in, without the permission | 403 | `Bearer error="insufficient_scope"` | `Authorization.PermissionMissing` |
| an endpoint that says nothing | 401 or 403 | as above | `Authorization.AccessNotStated` on the 403 |
| a role or a policy not met | 403 | as above | `Authorization.NotAllowed` |
| the keys were never fetched | 503, `Retry-After` | | `Authorization.KeysUnavailable` |

**What has to say it is open.** `MapHealthEndpoints()` and Observability's `MapServiceMetrics()` do already. Whatever
else a framework or a package maps needs `AllowAnonymous()`, or it answers 401:

```csharp
app.MapOpenApi().AllowAnonymous();
app.MapStaticAssets().AllowAnonymous();
```

Four things besides endpoints:

- `WebApplication` adds the authorization middleware itself; a host that builds its pipeline by hand (a `Startup`)
  calls `UseAuthorization()` after `UseRouting()`, or nothing refuses the endpoint that says nothing;
- a path nobody mapped stays a 404. So does whatever a middleware after `UseAuthorization()` would have answered
  without an endpoint: put `UseStaticFiles()` before it;
- `UseCors()` comes before `UseAuthorization()`, or a browser's preflight request is refused;
- a service with an `IAuthorizationMiddlewareResultHandler` of its own registers it after `AddEndpointPermissions`, and
  then `Count`, the metric and the problem details below and above are that handler's business.

**Moving a service that has callers without a login.** Refusing is the default. To find the callers that send none
first, let the service only count:

```json
{ "EndpointPermissions": { "Mode": "Count" } }
```

`Count` lets through exactly what this check alone would refuse, logs it and counts it. Whatever the service asks for in
another way is enforced as ever: a role, a policy, a handler's own no, the service's fallback policy, and
`RequireAuthorization()`. So an endpoint that wants a login today keeps its `RequireAuthorization()` beside the new
`RequirePermission(...)` until the service refuses: `Count` would open it otherwise. While the keys were never fetched,
`Count` lets a call with a token through too (`keys_unavailable`), unless something else asks for a login: then it is
the 503. The start-up log warns while the mode is `Count`. The mode is read when the service starts, so going over to
`Refuse` takes a restart; any other value, a number included, stops the start.

**Seeing it.** The meter `Resrcify.SharedKernel.Web.Authorization` (Observability subscribes to it) counts
`endpoint.authorization.requests`, one for each call of an endpoint that isn't open:

| Tag | Values |
|---|---|
| `endpoint` | the methods and the route pattern: `GET /orders/{id}` |
| `outcome` | `allowed`, `counted` (let through, but `Refuse` would refuse it), `refused` |
| `reason` | `none`, `not_signed_in`, `invalid_token`, `keys_unavailable`, `permission_missing`, `access_not_stated`, `other_requirement` |
| `client` | not on `allowed`: the calling client by its checked token (`ClientClaimTypes`: `client_id` or `azp`), `unknown` without one, `other` past the first 100 |

No tag holds anything a caller can make up. A service with 50 endpoints and 10 clients has 50 series for what it allows
and, while it only counts, at most 50 x 10 for each reason; a client that gets in adds none. The same is logged: the
first of each endpoint, reason and client as a warning, the same again at Debug. Never the token, a header, or the path
with its values.

A service is ready for `Refuse` when nothing was `counted` for as long as its rarest caller takes to come back.

**The test that finds a forgotten endpoint.** `app.GetEndpointAccessAsync()` reads who may call each endpoint from the
app itself; ArchitectureTesting's `ConventionalEndpointAccessTests` fails for one that says nothing, and for an open
one that isn't on the test's list.

### Calling a protected API as the service account

A service calls another's protected API as itself, with a token from the sign-in service: the OAuth 2.0 client
credentials grant (RFC 6749, section 4.4), which any OAuth 2.0 or OpenID Connect provider speaks.

```json
{ "ServiceAccount": { "TokenUrl": "https://login.example.com/oauth/token", "ClientId": "shop", "ClientSecret": "…" } }
```

```csharp
services.AddServiceAccountTokens(configuration)          // the ServiceAccount section (another name as the second argument)
    .AddResultResilience(ConfigureTokenResilience);      // the token request's own client
services.AddHttpClient("catalogue", ConfigureCatalogueClient)
    .AddResultResilience(ConfigureCatalogueResilience)
    .AddServiceAccountToken();                           // after the resilience: each attempt carries a token
```

The section (`ServiceAccountOptions`) is validated when the host starts; the secret belongs in the environment or a
secret store:

| Key | Default | |
|---|---|---|
| `TokenUrl`, `ClientId`, `ClientSecret` | required | |
| `RequireHttps` | `true` | the secret and the token travel to and from `TokenUrl`: `false` only over a network you trust |
| `ClientAuthentication` | `Basic` | the id and the secret in the `Authorization` header (every provider must take it), or `Body`: in the form |
| `Scope` | | the scopes to ask for, with spaces between them |
| `Parameters` | | what else the provider wants in the form, e.g. `"audience": "https://catalogue.example.com"` |
| `RenewAfter` | `0.5` | the part of its lifetime after which a token is renewed, while the calls go on with it |
| `RenewBeforeExpiry` | one minute | from then a call waits for the new token |
| `SendWithoutToken` | `false` | whether a call is sent without a login when there is none |

A token is asked for when the first call needs it, once however many calls wait. It is renewed at half of its life
without holding a call up, so the sign-in service may be down for the other half unnoticed, and used to its end when no
new one can be had. A token that lives no longer than `RenewBeforeExpiry`, or doesn't say how long it lives, is used
once. A 401 from the service called has the token renewed for the next call; the call itself is not retried. After a
renewal that failed, and after one a 401 asked for, half a minute passes before the next: a service that refuses
everything doesn't make each call ask for a login.

When there is no token, the call isn't sent: it is answered with a 503 whose problem details carry
`ServiceAccount.SignInFailed` (`ExternalFailure`), which `ToResultAsync` reads as that error, and the next call asks
again. With `SendWithoutToken` it is sent without one instead, for a service that only counts who sends a login: only
the first call waits for the sign-in service then, and after a failure the calls go on at once while it is asked again
every half minute. Turn it off when the service called starts to refuse.

Neither the token nor the secret is logged: a failed request is a warning with the client id, the status and the
standard's error code. The token request follows no redirect and gives up after ten seconds (a resilience pipeline's
longer total timeout raises it).

### API versioning and the OpenAPI documents

The versioning every service sets up, in one call, and the version set its endpoints use
(`Resrcify.SharedKernel.Web.Versioning`):

```csharp
// Infrastructure (or wherever the service registers its HTTP surface)
services.AddServiceApiVersioning();                                            // the version in the query string or URL
services.AddServiceApiVersioning(new MediaTypeApiVersionReader("api-version")); // the version in the media type

// Program.cs
app.MapApiEndpoints();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// An endpoint
app.MapGet(Routes.Shards.Get, handler)
    .WithApiVersionSet(ApiVersioning.VersionSet)
    .HasApiVersion(new ApiVersion(1, 0));
```

`AddServiceApiVersioning` reports the supported versions (`api-supported-versions`), takes a request without a version
as 1.0, groups the API explorer by `'v'VVV` with the version substituted in the URL, and adds an OpenAPI document per
version (`/openapi/v1.json`; a version the service doesn't have is a 404): ASP.NET Core's own documents, one per group
the API explorer finds, each saying its version (title, `info.version`, deprecated operations, the `api-version`
parameter). Its `versionReader` is where a request names its version: left out, Asp.Versioning's
own (the `api-version` query string, or a URL segment); `MediaTypeApiVersionReader("api-version")` reads
`Accept: application/json; api-version=1.0` instead (an unsupported version there is a 406, in the query string a
400). It is wire behaviour: keep the reader the service has. `configureOpenApi` configures the documents
(ASP.NET Core's `OpenApiOptions`, for every version's document: `options => options.AddSchemaTransformer(...)`). It
returns Asp.Versioning's builder, for anything more.
`ApiVersioning.VersionSet` is version 1.0, reported. It is complete from the start and no endpoint changes it, so the
hosts of a process (tests' hosts, side by side) share it safely: Asp.Versioning's own set records every version an
endpoint declares in a collection that isn't safe to write from two threads, and before 4.11.0 hosts building their
endpoints at the same time could corrupt it. An endpoint whose version the set doesn't hold fails as the endpoints are
built, saying so; give it a version set of its own (`app.NewApiVersionSet()`). `app.CreateApiVersionSet()` has nothing
left to build: a `Program` that calls it needn't change, and a new one leaves it out.

### The CORS policy

```csharp
services.AddServiceCors("ShardCors");   // Presentation's registration
app.UseCors("ShardCors");               // Program.cs
```

A named policy allowing any origin, header and method, without credentials: the one every service defined. CORS isn't
the authorization boundary: bearer tokens, which a browser never attaches on its own, guard every non-anonymous route,
and `AllowAnyOrigin` excludes `AllowCredentials`, so no cookie or credentialed cross-site request rides it. A service
that restricts its origins registers a policy of its own.

### Modules

An app can be a list of modules (5.1.0, opt-in): each a named set of features owning every type in its namespaces, with
its registration and its endpoints. The list's order is the only order (registration, the mediator's module behaviors,
mapping), and a module that isn't listed isn't there at all: the packages read the app's `ModuleScope` and leave its
handlers, validators, feature steps, endpoints, consumers, jobs and sagas out. Without `AddModules`, nothing changes.

```csharp
internal sealed class OrdersModule : IWebAppModule, IMediatorModule
{
    public string Name => "Orders";
    public IReadOnlyList<string> Namespaces { get; } = ["Shop.Orders"];   // Shop.Orders.Application, .Infrastructure, ...

    public void Register(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<OrdersDbContext>("orders");             // UnitOfWork.Postgres: its own schema and outbox
        builder.Services.AddOrders();                                     // its own services, validated options
    }

    public void ConfigureMediator(ModuleBehaviors behaviors)              // optional: behaviors of its own
        => behaviors.AddOpenBehavior(typeof(OrderAuditPipelineBehavior<,>));

    public void Map(IEndpointRouteBuilder endpoints)
        => endpoints.MapOrders();
}

// Program.cs
var modules = builder.AddModules(new OrdersModule(), new BillingModule());   // the scope first, then each module
builder.Services.AddMediator(cfg => cfg
    .RegisterServicesFromAssemblies(modules.Owns, typeof(OrdersModule).Assembly)
    .AddStandardBehaviors());                                             // UnitOfWork: the request's module's database
builder.Services.AddMessageBus(bus => bus.UseRabbitMqFromConfiguration().WithInputQueue("shop").AddEventHandlers());
...
app.MapModules();                                                         // each module's endpoints, in order
```

- `AddModules` registers the `ModuleScope` before any module registers, so whatever a module and the packages after it
  register sees it; call it before `AddMediator` and `AddMessageBus`. It returns the scope (`Owns`, `ModuleOf`).
- `AddEndpoints` / `MapEndpoints` keep the `IEndpoint`s a listed module owns.
- A type belongs to the module whose namespace prefix is its namespace or starts it up to a dot (the longest, when they
  nest). Shared code (a module of no types) and the host's own types belong to no module: give the host's handlers and
  endpoints a module of their own if it has any.
- A module reaches another only through its public surface, e.g. `Shop.Orders.Contracts` (its integration events),
  never its DbContext: `ConventionalModuleTests` (ArchitectureTesting) checks it, and that the container holds only the
  listed modules' handlers and consumers.
- Telemetry: a module's requests carry the `module` tag (span, `mediator.request.duration`) and log with a `Module`
  scope property; a module's database health checks are tagged `module:<name>`.

#### A module's own endpoints, its behaviors among the standard ones, its telemetry (5.2.0, opt-in)

A module can register and map its endpoints itself, e.g. to put all of its routes behind a policy in one image and not
in another; place its mediator behaviors between the standard ones; and add its part to the app's telemetry. Each is
an opt-in hook; an app that uses none of them behaves as with 5.1.0.

```csharp
internal sealed class GameCallsModule(Action<AuthorizationPolicyBuilder>? policy = null)
    : IWebAppModule, IMediatorPipelineModule, ITelemetryModule
{
    public string Name => "GameCalls";
    public IReadOnlyList<string> Namespaces { get; } = ["Shop.GameCalls"];

    public void Register(IHostApplicationBuilder builder)
        => builder.Services.AddModuleEndpoints(this, typeof(GameCallsModule).Assembly);   // its IEndpoints only

    public void ConfigurePipeline(ModulePipeline pipeline)                // Mediator: placed by name
        => pipeline
            .Use(StandardBehavior.NonConcurrent)
            .InsertAfter(StandardBehavior.Validation, typeof(GuestAuthPipelineBehavior<,>));

    public void ConfigureTelemetry(ServiceTelemetryOptions telemetry)     // Observability: its meter
        => telemetry.Meters.Add(GameCallsMetrics.MeterName);

    public void Map(IEndpointRouteBuilder endpoints)
    {
        if (policy is null)
        {
            endpoints.MapModuleEndpoints(this);
            return;
        }

        var group = endpoints.MapGroup(string.Empty);                     // no prefix: every route requires the policy
        group.RequireAuthorization(policy);
        group.MapModuleEndpoints(this);
    }
}

// Program.cs
var modules = builder.AddModules(new GameCallsModule(admins), new UsersModule());
builder.Services.AddMediator(cfg => cfg
    .RegisterServicesFromAssemblies(modules.Owns, typeof(GameCallsModule).Assembly)
    .AddModuleStandardBehaviors(modules));                                 // Logging, Validation + what the modules use
builder.Services.AddServiceTelemetry("shop", builder.Configuration);       // asks each ITelemetryModule, after AddModules
```

- `services.AddModuleEndpoints(module, assemblies)` registers the `IEndpoint`s of the assemblies that the module owns
  (by the app's scope; without one, by the module's namespaces), and `endpoints.MapModuleEndpoints(module)` maps the
  registered ones it owns into the builder given: the app, or a group (a prefix, a policy for all of them). Both refuse
  a module the app doesn't list. Registered module by module, the endpoints keep the modules' order.
- `IMediatorPipelineModule` (Mediator) and `cfg.AddModuleStandardBehaviors(modules)`: see the Mediator package's README,
  "Modules". `ITelemetryModule` (Observability): see its README.
- `ModuleScope.IsWithin(type, namespaces)` (Abstractions) is the scope's rule without a scope, for a tool's or a test's
  container holding some modules' features
  (`cfg.RegisterServicesFromAssemblies(type => ModuleScope.IsWithin(type, features), assembly)`).

## Common issues

- If response serialization differs between minimal APIs and controllers, ensure both `JsonOptions` and MVC JSON options are configured.
- If status codes look wrong, verify error classification (`ErrorType`) at the source.

## Sample project

See `samples/Resrcify.SharedKernel.WebApiExample` for practical usage in controllers and endpoint flows.