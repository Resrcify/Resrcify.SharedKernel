# Resrcify.SharedKernel.IntegrationTesting

`Resrcify.SharedKernel.IntegrationTesting` holds the integration-test fixtures the services share: PostgreSQL and
RabbitMQ in Testcontainers, and a host fixture that runs a service's `Program` in-process on them.

## Table of Contents

- [What you get](#what-you-get)
- [Prerequisites](#prerequisites)
- [Install](#install)
- [Hosting a service: `ServiceHostFixture<TProgram>`](#hosting-a-service-servicehostfixturetprogram)
  - [Settings](#settings)
  - [A shared network](#a-shared-network)
  - [Starting more: `StartDependenciesAsync`](#starting-more-startdependenciesasync)
  - [Getting the started host ready: `OnHostStartedAsync`](#getting-the-started-host-ready-onhoststartedasync)
  - [A service without a database](#a-service-without-a-database)
  - [What a service changes](#what-a-service-changes)
  - [A Program with its own configuration builder](#a-program-with-its-own-configuration-builder)
  - [What the service logged: `Logs`, `RenderedLogs`](#what-the-service-logged-logs-renderedlogs)
  - [The message bus on the test harness: `UsesMessageBusTestHarness`](#the-message-bus-on-the-test-harness-usesmessagebustestharness)
- [Holding a service's jobs: `PauseCommandJob`, `PauseAllJobs`, `JobRuns`](#holding-a-services-jobs-pausecommandjob-pausealljobs-jobruns)
- [Signing requests in: `AddTestAuthentication`](#signing-requests-in-addtestauthentication)
- [The mediator's requests: `RecordHandledRequests`, `ThrowFor`](#the-mediators-requests-recordhandledrequests-throwfor)
- [Waiting for what a test expects: `Waiting/`](#waiting-for-what-a-test-expects-waiting)
- [Container fixtures](#container-fixtures)
  - [A production-like broker](#a-production-like-broker)
  - [Events on a real broker: `PublishedEventListener`](#events-on-a-real-broker-publishedeventlistener)
- [Another service's image: `ImageUnderTest`](#another-services-image-imageundertest)

## What you get

- `ServiceHostFixture<TProgram>` (`Factories/`): a `WebApplicationFactory<TProgram>` and xUnit v3 fixture that starts
  PostgreSQL (unless the service has none), RabbitMQ when asked and whatever else the service starts in
  `StartDependenciesAsync`, hands the host the conventional settings through its configuration, starts the host and
  lets the service get it ready in `OnHostStartedAsync` (pause its jobs, seed data).
- `IntegrationFactoryBase<TProgram>` (`Factories/`): a `WebApplicationFactory` whose subclass supplies settings, for
  hosts that own no containers. The settings win over `appsettings*.json` and environment variables, with
  `WebApplication.CreateBuilder` and `Host.CreateDefaultBuilder` alike.
- `ServiceHostFixture.Logs`: what the host logged, through the logging abstraction and Serilog, in Microsoft's
  `FakeLogCollector`; `RenderedLogs`: its Serilog lines as production's console prints them;
  `UsesMessageBusTestHarness`: the service's buses on the message bus test harness, in memory.
- `PostgresContainerFixture`, `RabbitMqContainerFixture` (`Fixtures/`): one container each, on the images production
  runs, `postgres:18` and `rabbitmq:4.3.4-management` (the RabbitMQ Cluster Operator v2.23.0's default)
  (`RESRCIFY_TEST_POSTGRES_IMAGE` / `RESRCIFY_TEST_RABBITMQ_IMAGE` replace the image for every fixture), their
  database and credentials set with init properties (no subclass), a readiness probe, `JoinNetwork(network, aliases)`,
  and for RabbitMQ production's queue defaults (`ProductionQueueDefaults`), `QueuesAsync`, `AddQuorumVirtualHostAsync`,
  `Connection` and `WaitForExchangePublish`.
- `ImageUnderTest`, `ImageAcquisition` (`Containers/`): another service's image in a system or end-to-end test, pulled
  fresh (or pinned by digest), and a `[tested against]` line saying exactly which build ran.
- `HangGuard`, `AwaitableLog<T>`, `CallCounter`, `Gate` (`Waiting/`): waiting for a signal instead of a deadline,
  with one limit that only catches a hang, and holding a call in flight until the test lets it go.
- `PauseCommandJob<TCommand>()`, `PauseJob<TJob>()`, `PauseAllJobs()`, `JobRuns` (`Jobs/`): a service's scheduled jobs
  paused before its scheduler starts, and one job run now with the test waiting until that run is over.
- `AddTestAuthentication()`, `TestUser` (`Authentication/`): requests signed in from headers, as a user with the roles,
  permissions and claims the test names.
- `RecordHandledRequests(handled)`, `HandledRequests`, `ThrowFor<TRequest>(exception)` (`Requests/`): what the host's
  mediator handled, awaitable, and a request made to throw as if its handler had.
- `PostgresContainerFixture.DatabaseSettings()`, `RabbitMqContainerFixture.MessageBusSettings()`: the `Database:*` and
  `MessageBus:*` settings for a host the test builds itself.
- `AddIsolatedDatabaseAsync(postgres, create)` (`Fixtures/`): a database of the host's own, made by the test and named
  in the host's configuration.
- With Resrcify.SharedKernel.MessageBus.Testing (which this references): `PublishedEventListener`, a subscriber to
  the integration events a service publishes on a real broker.

## Prerequisites

- .NET 11 SDK and Docker on the machine running the tests.

## Install

```xml
<PackageReference Include="Resrcify.SharedKernel.IntegrationTesting" Version="<latest>" />
<!-- Its build targets find the service's content root for WebApplicationFactory. -->
<PackageReference Include="Microsoft.AspNetCore.Mvc.Testing" />
```

## Hosting a service: `ServiceHostFixture<TProgram>`

```csharp
public sealed class ShardHostFixture
    : ServiceHostFixture<Program>
{
    // The service's database and credentials; production's image. null: no database.
    protected override PostgresContainerFixture CreatePostgres()
        => new() { Database = "ShardDb", Username = "ShardUser", Password = "K33pTr4ck" };
    // null (the default): no broker. Production's quorum queues and delivery limit.
    protected override RabbitMqContainerFixture? CreateRabbitMq()
        => new() { ProductionQueueDefaults = true };
    protected override bool UsesNetwork => true;                                               // see below

    protected override void ConfigureSettings(IDictionary<string, string?> settings)
        => settings["Patreon:Token"] = "test";

    protected override void ConfigureTestServices(IServiceCollection services)
        => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock()));
}

[CollectionDefinition(Name)]
public sealed class ShardIntegrationCollection
    : ICollectionFixture<ShardHostFixture>
{
    public const string Name = nameof(ShardIntegrationCollection);
}
```

When it starts (`InitializeAsync`) it starts the containers (at once), adds the conventional settings, runs
`StartDependenciesAsync`, then `ConfigureSettings`, then builds and starts the host (a plain `WebApplicationFactory`
would wait for the first `CreateClient()` or `Services`), then runs `OnHostStartedAsync`. `Postgres`, `RabbitMq`,
`Network` and `Settings` are there for the tests. Disposing it stops the host, then what was handed to
`DisposeWithFixture` (last first), then the containers, then deletes the network. A start that fails (a container,
`StartDependenciesAsync`, `ConfigureSettings`, the host's own start, `OnHostStartedAsync`) tears down what it had
started the same way before it throws, so nothing is left running, and the failure is the fixture's, not the first
test's. What it throws is the start's own failure (a hosted service's exception, say), with the teardown's failures
after it in an `AggregateException` when tearing down failed too.

### Settings

| Key | Value |
|---|---|
| `Database:Host`, `Database:Port` | the container's host and mapped port |
| `Database:Database`, `Database:Username`, `Database:Password` | what the container was created with |
| `MessageBus:Host`, `MessageBus:Port` | the broker's host and mapped AMQP port (with RabbitMQ only) |
| `MessageBus:Username`, `MessageBus:Password` | the broker's credentials (with RabbitMQ only) |
| `Migrations:Run` | `true` (with PostgreSQL only) |

`PostgresContainerFixture.DatabaseSettings()` (`CreateIsolatedDatabaseSettings()` for a database of its own) and
`RabbitMqContainerFixture.MessageBusSettings()` give the same keys for a host a test builds itself.
`ConfigureSettings` adds to them or changes them; the environment is `Development` (override `Environment`). They
reach the host with `UseSetting`, so `Program` sees them in `builder.Configuration` while it registers its services
(where `AddPostgresDbContext` binds `Database` and the services bind `MessageBus`), and as the last configuration
source, so they win over `appsettings*.json`, environment variables and the `Program`'s own sources on the generic
host (`Host.CreateDefaultBuilder` + `Startup`) too, where `UseSetting` alone lost to `appsettings.json`. They belong
to that host alone: nothing is
written to the process' environment, so two fixtures in two collections can run at once, each on its own containers.
The old fixtures' `Environment.SetEnvironmentVariable("Database__Host", ...)` were process-wide: they leaked into every
other collection and forced all tests into one.

The credentials come from the container's connection string, which Testcontainers doesn't quote: keep `;` out of a
test database's password.

### A shared network

With `UsesNetwork`, the fixture creates a network and puts PostgreSQL on it as `postgres` and RabbitMQ as `rabbitmq`
(`PostgresNetworkAlias`, `RabbitMqNetworkAlias`). A container a test starts on `Network` (another service, say)
reaches them at `postgres:5432` and `rabbitmq:5672`, while the in-process host keeps using the mapped ports.

### Starting more: `StartDependenciesAsync`

A service that needs another container (SwgohApi's image on the fixture's network, say, whose URL goes into the
settings) starts it in `StartDependenciesAsync`. It runs once PostgreSQL, RabbitMQ and the network are up, with the
conventional `Settings` in place, and before `ConfigureSettings` and the host:

```csharp
public sealed class SentinelHostFixture
    : ServiceHostFixture<Program>
{
    private SwgohApiPod _swgohApi = default!;

    protected override PostgresContainerFixture? CreatePostgres() => new PostgresFixture();
    protected override RabbitMqContainerFixture? CreateRabbitMq() => new RabbitMqFixture();
    protected override bool UsesNetwork => true;          // the pod reaches rabbitmq:5672

    protected override async Task StartDependenciesAsync(CancellationToken cancellationToken)
        => _swgohApi = DisposeWithFixture(await SwgohApiPod.StartAsync(RabbitMq!, Network!, cancellationToken));

    protected override void ConfigureSettings(IDictionary<string, string?> settings)
        => settings["SwgohApiService:Url"] = _swgohApi.Url.ToString();
}
```

`DisposeWithFixture(x)` has the fixture dispose `x` when it is torn down: after the host has stopped, before RabbitMQ,
PostgreSQL and the network, the last one handed over first. It takes an `IAsyncDisposable` (a Testcontainers
container, or a container fixture of this package) and returns it for chaining, and may be called at
any time (a test that starts another pod later hands it over too). Hand a container over *before* starting it
(`var c = DisposeWithFixture(builder.Build()); await c.StartAsync(cancellationToken);`), so it is removed even if its
own start fails. The token is cancelled when the fixture is torn down.

### Getting the started host ready: `OnHostStartedAsync`

`OnHostStartedAsync(services, cancellationToken)` runs once, at the end of `InitializeAsync`: after the host has
started (its hosted services too, so Quartz's scheduler is running) and before the first test. `services` is the host's
root provider (`Services`); create a scope for scoped services. Sentinel's system tests pause the scheduled jobs, which
the tests then run on demand, and leave the outbox's on its schedule:

```csharp
public sealed class SentinelSystemHostFixture
    : ServiceHostFixture<Program>
{
    private static readonly string[] ScheduledJobs = ["UpdateGuildsJob", "UpdateTrackedPlayersJob", /* … */];

    protected override async Task OnHostStartedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var scheduler = await services.GetRequiredService<ISchedulerFactory>().GetScheduler(cancellationToken);
        foreach (var job in ScheduledJobs)
            await scheduler.PauseJob(new JobKey(job), cancellationToken);
        // or every job, the outbox's included: await scheduler.PauseAll(cancellationToken);

        await using var scope = services.CreateAsyncScope();
        await SeedAsync(scope.ServiceProvider, cancellationToken);   // data every test reads
    }
}
```

A failure in it tears down the host and everything started before it, like any failed start; it doesn't run when the
start failed earlier (the host's own start included). A job whose trigger fires as the scheduler starts may run once
before the hook pauses it: give such a job a start delay if a test can't tolerate that run.

Pausing a job before the scheduler starts leaves no such run: `services.PauseCommandJob<TCommand>()` in
`ConfigureTestServices` (see [Holding a service's jobs](#holding-a-services-jobs-pausecommandjob-pausealljobs-jobruns)).

### A service without a database

`CreatePostgres()` returning `null` starts no PostgreSQL and gives no `Database:*` or `Migrations:Run` settings
(Discord's bot has no database); reading `Postgres` then throws `InvalidOperationException`.

```csharp
protected override PostgresContainerFixture? CreatePostgres() => null;
```

### What a service changes

Before (~55 lines per service):

```csharp
public sealed class ShardHostFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public PostgresFixture Postgres { get; } = new();
    public RabbitMqFixture RabbitMq { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Postgres.InitializeAsync();
        await RabbitMq.InitializeAsync();
        Environment.SetEnvironmentVariable("Database__Host", Postgres.Host);
        // ... nine more
    }

    async ValueTask IAsyncLifetime.DisposeAsync() { ... }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development");
}
```

After: the class above. The service's `PostgresFixture` / `RabbitMqFixture` subclasses, which only set credentials
(and an image), go: their values move into `CreatePostgres()` / `CreateRabbitMq()` as init properties
(`Database`, `Username`, `Password`), and the image stays production's. A `RabbitMqFixture` that built its own network
can drop it for `UsesNetwork` (its alias is the same, `rabbitmq`). Tests reach the containers as `host.Postgres` /
`host.RabbitMq`, the broker as the bus connects to it as `host.RabbitMq.Connection`, and its user as
`host.RabbitMq.BrokerUsername` / `BrokerPassword`.

### What the service logged: `Logs`, `RenderedLogs`

`Logs` is Microsoft's `FakeLogCollector` (Microsoft.Extensions.Diagnostics.Testing): every line the host logged that
its own level filters let through, with its category, level, message, exception and structured state.

```csharp
await client.PostAsJsonAsync("/shards", request);
var warning = host.Logs.GetSnapshot().ShouldHaveSingleItem(record => record.Level == LogLevel.Warning);
```

It hears both ways a service logs: through a provider of the logging abstraction, and, for a service on Serilog,
through a sink registered in the container, which `AddServiceTelemetry`'s Serilog reads (`ReadFrom.Services`). A line
arrives once (Serilog bypasses the abstraction's providers). A service setting up Serilog itself without
`ReadFrom.Services(provider)` is heard through the providers only, i.e. not at all. `Logs.Clear()` between tests in a
shared fixture.

`RenderedLogs` holds what the host logged through Serilog as production's console prints it: each line's level,
template and message as `RenderedCompactJsonFormatter` (the formatter the services' `appsettings.Production.json`
configures) renders `@m`. Serilog quotes a string property there unless the template says `:l`, which `Logs`, rendered
as the logging abstraction does, never shows:

```csharp
var line = host.RenderedLogs.Lines.ShouldHaveSingleItem(line => line.Template == "Sync of {Shard} failed");
line.Message.ShouldBe("Sync of \"alpha\" failed");   // production's console, quotes included
```

It is a sink registered in the container next to `Logs`' (`ILogEventSink`), so it hears a service whose Serilog reads
them (`AddServiceTelemetry`, `ReadFrom.Services`), and nothing otherwise. `RenderedLogs.Clear()` between tests.

### The message bus on the test harness: `UsesMessageBusTestHarness`

```csharp
public sealed class HarnessShardHostFixture : ServiceHostFixture<Program>
{
    protected override bool UsesMessageBusTestHarness => true;   // no broker: CreateRabbitMq stays null

    protected override PostgresContainerFixture CreatePostgres()
        => new() { Database = "ShardDb", Username = "ShardUser", Password = "K33pTr4ck" };
}

// In a test:
await host.Harness.Published.WaitForAsync<ShardCreated>(e => e.Name == "Main");
await using var players = await host.BusNetwork.StartResponderAsync<GetPlayer, PlayerProfile>(...);
```

The fixture calls `AddMessageBusTestHarness(BusNetwork)` after the service's registrations, so every bus of the
service runs in memory on `BusNetwork`, whatever transport it configured (no `MessageBus:*` settings are needed),
recorded by `Harness` (the service's `MessageBusTestHarness`; reading it without the switch throws). It replaces the
`BusNetwork` property and the `ConfigureTestServices(services => services.AddMessageBusTestHarness(BusNetwork))` each
service's `Harness*HostFixture` wrote.

### A Program with its own configuration builder

A `Program` that reads a configuration it builds itself never sees the fixture's settings:

```csharp
var configuration = new ConfigurationBuilder()      // Tournament's Program.cs
    .AddJsonFile("appsettings.json")
    .AddEnvironmentVariables()
    .Build();
builder.Services.AddPersistenceServices(configuration);
```

`builder.Configuration` already has the same JSON files, environment variables and command line: pass it instead
(`AddPersistenceServices(builder.Configuration)`) before moving such a service to this fixture.

## Holding a service's jobs: `PauseCommandJob`, `PauseAllJobs`, `JobRuns`

A scheduled job that fires inside a test host changes the state under the test (and logs between its lines). Pause it
before the scheduler starts, in `ConfigureTestServices`; its trigger stays, and the test runs it when it wants a run:

```csharp
protected override void ConfigureTestServices(IServiceCollection services)
    => services
        .PauseCommandJob<UpdateGuildsCommand>()           // the command job sending it, whichever overload scheduled it
        .PauseCommandJob<CountGuildsCommand, Result<int>>()
        .PauseJob<HeartbeatJob>();                        // a job class, under the key AddIntervalJob gives it

// In a test: run it now, and wait until that run is over.
var runs = await JobRuns.ListenToAsync(host.Services);
await runs.RunCommandJobAsync<UpdateGuildsCommand>();
```

The pause runs as a hosted service added after the service's own, so after Quartz's, which starts the scheduler only
once the application has started (Quartz's default): every time, before any trigger fires. The host fails to start when
the scheduler started first (Quartz's `AwaitApplicationStarted` turned off) or has no such job (scheduled under another
key, or not at all), instead of leaving it running silently. `JobRuns` triggers the job through the host's own
scheduler (a paused job runs too) and waits until the run is completely over: until its trigger completes, after every
job listener has run. A run that throws or is vetoed fails the wait with its reason; a command job whose command
returned a failed `Result` has run, and what it did is read from the state or from the handled requests.

To hold every job, those a test never runs included, pause them all:

```csharp
protected override void ConfigureTestServices(IServiceCollection services)
    => services.PauseAllJobs();
```

Pausing a job pauses the triggers it has; a trigger added later, a one-off run the service asks for itself (an outbox
wake-up's `TriggerJob`), would still fire. `PauseAllJobs()` pauses before the start every trigger group, the default
one (where such a run's trigger goes) and every job group, so a trigger added later to any of them is stored paused and
never fires. A run asked for through `JobRuns` is let go: it still runs.

## Signing requests in: `AddTestAuthentication`

```csharp
protected override void ConfigureTestServices(IServiceCollection services)
    => services.AddTestAuthentication();   // options => options.PermissionClaimType = "permissions", to match the service

// In a test.
var admin = host.CreateClient().SignedInAs(new TestUser("admin-1") { Roles = ["Admin"] });
using var request = new HttpRequestMessage(HttpMethod.Post, "/orders");
request.SignedInAs(new TestUser("user-1") { Permissions = ["orders.write"], Claims = [new("department", "sales")] });
```

The test scheme (`Test`) becomes the default for authenticating, challenging and forbidding, over the service's own:
the service's endpoints, policies and `GetUserId` run as in production, with no identity provider. A request names its
user in `X-Test-User` (the `NameIdentifier`, `sub` and `Name` claims); `X-Test-Role`, `X-Test-Permission` (claim type
`scope` unless set, where `AddEndpointPermissions` reads them) and `X-Test-Claim` (`type=value`) add to it, each comma-separated or repeated. Without
`X-Test-User` the request is anonymous, so the endpoint answers 401, and a user without what a policy needs gets 403.
`TestUser` writes the headers, replacing a user written before.

## The mediator's requests: `RecordHandledRequests`, `ThrowFor`

```csharp
public HandledRequests Handled { get; } = new();

protected override void ConfigureTestServices(IServiceCollection services)
    => services
        .RecordHandledRequests(Handled)                   // outermost: recorded once the unit of work committed
        .ThrowFor<GetLeaguesQuery>(new TimeoutException("The database didn't answer."));

// In a test: the event's command finished, so its effect, or the lack of one, can be read.
var renamed = await host.Handled.WaitForAsync<RenameGuildCommand>(command => command.GuildId == guildId);
```

`HandledRequests` holds every request the host's mediator handled, with its answer (or what it threw), in the order
they finished. `WaitForAsync<TRequest>(match, count)` completes with the first `count` matching ones, at once if they
finished already; only a hang ends it (`HangGuard`). With `HandledRequestsPosition.Innermost` the recorder sits right
around the handler, inside the service's behaviors (its locks, its transaction): `WaitUntilEnteredAsync<TRequest>()`
completes while a request is in its handler, and `StepsOf<TRequest>()` shows how requests of a type entered and left it
(one at a time under a non-concurrent lock, or overlapping). Requests whose handler answers with a `ValueTask` are
recorded too.

`ThrowFor<TRequest>(exception)` (or a factory from the request) makes every request of that type throw in place of its
handler, from inside the service's behaviors, so its unit of work, logging and exception handling meet the exception as
they would a failing handler. Both go in `ConfigureTestServices`, after the service's own registrations: the
container's first pipeline behavior is the outermost, its last the innermost (record innermost before `ThrowFor`, so
the thrower stays the innermost).

## Waiting for what a test expects: `Waiting/`

A test waits for its condition itself, never for a time: a correct but slow run (a loaded CI runner) then passes,
and a fast run doesn't wait for nothing.

- **`AwaitableLog<T>`**: what a recorder or spy saw. `Add(entry)` records; `WaitForAsync(matches)` completes with the
  first matching entry, at once if it is already there, or as soon as it is added. `Entries` lists them in order.
- **`CallCounter`**: calls a stand-in received. `Increment()` counts one; `ReachedAsync(n)` completes once `n` were made.
- **`Gate`**: a call held in flight. A stand-in calls `PassAsync(ct)` at the point to hold (a delegating handler in
  front of the upstream); the test calls `Hold()` (every call from now on) or `HoldNext()` (only the next one),
  `WaitUntilHeldAsync()` for a call to get there, acts while it is held (a second request while the first holds its
  lock), then `Release()`. While nothing is held `PassAsync` returns at once.
- **`HangGuard`**: the only limit. `AwaitAsync(signal, "what it waits for", diagnostics)` awaits a signal and fails
  with a `TimeoutException` naming what it waited for (and the diagnostics: a container's log, the last state seen)
  only after `HangGuard.Limit`, 10 minutes, far beyond any correct run. `UntilAsync(holds, …)` checks state every
  250 ms until it holds: only for state another process knows with no signal to wait on (a container's readiness,
  a row another service writes).

```csharp
var calls = new CallCounter();
var replies = new AwaitableLog<PingReply>();
// … a stand-in increments calls, a consumer adds replies …

await HangGuard.AwaitAsync(calls.ReachedAsync(3), "three calls to SwgohApi");
var reply = await HangGuard.AwaitAsync(replies.WaitForAsync(r => r.Id == id), $"the reply to {id}");
```

The limit is a hang detector, not an assertion: a passing run never comes near it, so a generous one costs nothing but
the time a broken run takes to fail. Ten minutes covers the slowest correct waits the services have (a cold image pull
on a CI runner, a large download through a stand-in); the services' copies used 5 and 10 minutes, and the longer one is
kept so no correct wait is cut short. Pass `limit:` to fail a broken run sooner. A deterministic test of the guard
itself passes `limit: TimeSpan.Zero` (and `UntilAsync` `checkEvery: TimeSpan.Zero`).

## Container fixtures

Use them on their own (`IClassFixture<PostgresContainerFixture>`) when a test needs a database but no host;
`CreateIsolatedConnectionString()` gives each test class a database of its own, and `DatabaseSettings()` /
`CreateIsolatedDatabaseSettings()` the same as `Database:*` settings for a host the test builds itself
(`RabbitMqContainerFixture.MessageBusSettings()` for the broker, of a virtual host of its own when given its
connection). Set the database and credentials with
init properties (`new PostgresContainerFixture { Database = "ShardDb", Username = "ShardUser", Password = "..." }`,
`new RabbitMqContainerFixture { Username = "messageUser", Password = "..." }`), or in a subclass' constructor when xUnit
needs a type of its own (`public ShardPostgres() => Database = "ShardDb";`). Both default to the images production
runs: leave `Image` alone (a test on another version proves less), and try another version for a whole run with
`RESRCIFY_TEST_POSTGRES_IMAGE` / `RESRCIFY_TEST_RABBITMQ_IMAGE`. `Configure` (a subclass) still sets any other builder
option.

A host the test builds itself over a database of its own (one the test makes, migrates and disposes) gets both in
one call: `AddIsolatedDatabaseAsync` names a fresh database, has the test make it under that name, and writes the
`Database:*` settings naming it.

```csharp
var builder = WebApplication.CreateBuilder();
var database = await builder.Configuration.AddIsolatedDatabaseAsync(
    postgres,
    name => IsolatedServiceDatabase.CreateAsync(postgres, name));
// ... the host's services
var app = builder.Build();
await app.StartAsync();
return new EndpointHost(app, database); // disposes the database with the app
```

Configuring the host from the database instead (`postgres.DatabaseSettings(database.Name)` after the database is made)
works the same, but CA2000 then reports the disposable database as never disposed, though the host owns it; the call
above passes the analyzer with warnings as errors.

### A production-like broker

Production's RabbitMQ declares a queue without a type as a quorum queue and gives every queue a delivery limit of a
million (RabbitMQ 4 limits a quorum queue to 20 redeliveries otherwise): Resrcify.Kubernetes' `additionalConfig`.

```csharp
new RabbitMqContainerFixture { ProductionQueueDefaults = true }      // the whole broker, as production

var quorum = await rabbitMq.AddQuorumVirtualHostAsync();             // or one virtual host of a shared broker
await host.StartAsync(quorum);                                       // a RabbitMqConnection in that virtual host

var queues = await rabbitMq.QueuesAsync(quorum.VirtualHost);         // name, type (classic, quorum), exclusive
queues.ShouldContain(new RabbitMqQueue("shardmanagement", "quorum", Exclusive: false));
```

`ProductionQueueConfig` is the configuration it mounts (`/etc/rabbitmq/conf.d/90-production-queues.conf`).

### Events on a real broker: `PublishedEventListener`

`PublishedEventListener` (Resrcify.SharedKernel.MessageBus.Testing) subscribes to a service's integration events on a
real broker as another service would: a bus of its own with an input queue of its own, bound to each event's topic
(its wire name), recording what arrives.

```csharp
await using var events = await PublishedEventListener.StartAsync(
    host.RabbitMq!.Connection,
    listen => listen.Listen<ShardCreated>().Listen<ShardRenamed>("ShardRenamedV2"));   // a wire name of its own
await client.PostAsJsonAsync("/shards", request);
var created = await events.Received.WaitForAsync<ShardCreated>(e => e.Name == "Main");
```

Start it before the publish (a publish before its queue is bound has nowhere to go); disposing it unsubscribes and
stops it. It replaces Shard's `TopicListener` (raw RabbitMQ on `RebusTopics`) and Sentinel's `EventSubscriber`.

## Another service's image: `ImageUnderTest`

A system or end-to-end test that runs another service's image needs to know it ran the release it meant to. One
`ImageUnderTest` per image per run (a static of the fixture) starts every container of that image:

```csharp
private static readonly ImageUnderTest Orders = new(
    service: "Orders",
    reference: Environment.GetEnvironmentVariable("ORDERS_IMAGE") ?? "ghcr.io/acme/orders:latest",
    origin: Environment.GetEnvironmentVariable("ORDERS_IMAGE") is null ? "the default" : "ORDERS_IMAGE",
    acquisition: Environment.GetEnvironmentVariable("ORDERS_IMAGE_LOCAL") is "1" ? ImageAcquisition.LocalOnly : ImageAcquisition.PullFresh,
    overrides: "set ORDERS_IMAGE (a tag or a digest), or ORDERS_IMAGE_LOCAL=1 to run the local copy");

var container = await Orders.StartAsync(builder => builder
    .WithNetwork(network)
    .WithEnvironment("ConnectionStrings__Database", connectionString)
    .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPath("/health/ready"))));
```

- **`ImageAcquisition.PullFresh`** (for CI): the run's first container pulls the image (Testcontainers'
  `PullPolicy.Always`), so a stale local copy of a moving tag like `latest` never stands in for a newer release; a
  failed pull fails the run, naming the image, its registry (`docker login …`) and `overrides`, and never falls back
  to the local copy. **`ImageAcquisition.LocalOnly`** (offline, or an image built on this machine): the local copy,
  pulled only when there is none.
- **Pinned by digest** (`ghcr.io/acme/orders@sha256:…`): exactly that build, never re-pulled when present.
- After the first start, the run names the image by its registry digest, so every later container runs the same
  build even if the tag moves meanwhile, and `Description` (also written to the console once, for the CI log) says
  what it was:

```text
[tested against] Orders: ghcr.io/acme/orders:latest (the default; pulled fresh) = version 2.4.0, revision 1f3c9e2, ghcr.io/acme/orders@sha256:…, image sha256:…, created 2026-10-18T09:12:44Z
```

The version and revision come from the image's `org.opencontainers.image.version` / `.revision` labels
(`(unlabelled)` without them).
