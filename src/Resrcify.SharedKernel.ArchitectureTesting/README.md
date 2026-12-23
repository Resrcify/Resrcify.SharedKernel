# Resrcify.SharedKernel.ArchitectureTesting

Architecture tests for a layered Clean Architecture service, ready to inherit. Subclass a base in the service's
architecture-test project and xUnit v3 runs its tests there; no rules to write. The test project references
`xunit.v3.mtp-off` (or `xunit.v3`), as this package is built on xUnit v3.

## What you get

| Base class | Checks |
|---|---|
| `ConventionalLayerDependencyTests` | Dependencies point inward: a layer never depends on a higher tier or on a peer (Domain 0, Application 1, Persistence 2, Infrastructure and Presentation 3, Web 4), Web never reaches Domain and Presentation never reaches Persistence. Also which SharedKernel packages each layer may use (a custom layer: what the layers at its tier may use). |
| `ConventionalDomainTests` | Domain events are sealed and end with `Event`; entities have a private constructor; a value object written as a struct is `readonly` and implements `IEquatable<TSelf>` (a `readonly record struct` is both: when a value object should be a struct, and how a class value object compares without allocating, is in the DomainDrivenDesign README). The layout, by a type's folder (the last part of its namespace, so feature folders and a flat domain both fit): value objects in `ValueObjects` (a `ValueObject` or `SingleValueObject` class, or a class or struct implementing `IValueObject`, which every `ISingleValueObject` is), enums in `Enums`, domain events in `Events`, entities that aren't aggregate roots in `Entities`, aggregate roots in none of those (nor `Services`, `Errors`), and errors (a static `Error` or a factory of one) in `Errors`; a nested type counts in its outermost type's folder. Generated code is left out: a type marked `[GeneratedCode]`, and what an override of `IsLaidOut(Type)` leaves out (code a tool generates without that mark, e.g. a .proto's contracts, by namespace). A service not there yet overrides the rule (each is `virtual`) with a skip naming why, until it moves. |
| `ConventionalApplicationTests` | Commands, queries, requests and their handlers are sealed and named by convention (`…Command`, `…CommandHandler`, `…Query`, `…QueryHandler`, `…Request`, `…RequestHandler`); handlers return `Task<Result>`. In every layer, a request handler doesn't depend on `ISender` or `IMediator` ([below](#handlers-dont-send-requests)) nor on another handler, and a feature step is internal, sealed and depends on neither ([below](#handlers-dont-take-handlers-feature-steps-dont-send)); nor do validators or the app's own behaviors depend on `ISender` or `IMediator` ([below](#nothing-else-in-the-pipeline-sends)). |
| `ConventionalConfigurationTests` | In every layer, no type takes `IConfiguration` in a constructor: services get validated options (`IOptions<T>`); configuration is read at registration ([below](#configuration-is-read-at-registration)). |
| `ConventionalPresentationTests` | Endpoints implement `IEndpoint`, are sealed, expose a single map method and go through the mediator; so do controllers. |
| `ConventionalModuleTests` | In an app of modules: a module reaches another only through its public surface (`Contracts`), never another module's DbContext, and the app's container holds only its modules' handlers and consumers ([below](#modules-keep-to-their-boundaries)). |
| `ConventionalTestLayoutTests` | The app's test projects follow the structure of the projects they test: a test lies in the folder of what it tests and carries its name ([below](#test-projects-follow-what-they-test)). |
| `ConventionalEndpointAccessTests` | Every endpoint of the app names the permission it needs, or is open and on the test's list ([below](#every-endpoint-says-who-may-call-it)). |

The service's layer assemblies are found by name: a test project called `Titan.Shard.ArchitectureTests` uses every
referenced assembly named `Titan.Shard.<Layer>`. A layer the service doesn't have is skipped.

## Install

```sh
dotnet add package Resrcify.SharedKernel.ArchitectureTesting
```

Reference each layer project from the architecture-test project, so its assembly is found.

## Use

One class per base:

```csharp
public sealed class LayerTests : ConventionalLayerDependencyTests;
public sealed class DomainTests : ConventionalDomainTests;
public sealed class ApplicationTests : ConventionalApplicationTests;
public sealed class PresentationTests : ConventionalPresentationTests;
public sealed class ConfigurationTests : ConventionalConfigurationTests;
public sealed class TestLayoutTests : ConventionalTestLayoutTests;
```

Every test is `virtual`; skip one the service deliberately breaks, with the reason:

```csharp
[Fact]
public override void Commands_Should_HaveCommandPostfix()
    => Assert.Skip("This service names its commands after the RPC.");
```

Add a layer, or move one to another tier, by overriding `LayerTiers`; add rules the tiers can't express with
`ExtraForbiddenDependencies`:

```csharp
using Resrcify.SharedKernel.ArchitectureTesting.Layering;   // Layers
using Resrcify.SharedKernel.ArchitectureTesting.Tests;

public sealed class LayerTests : ConventionalLayerDependencyTests
{
    protected override IReadOnlyDictionary<string, int> LayerTiers
        => new Dictionary<string, int>(base.LayerTiers) { ["Bot"] = 4 };

    protected override IEnumerable<(string Source, string Target)> ExtraForbiddenDependencies
        => [.. base.ExtraForbiddenDependencies, ("Bot", Layers.Domain)];
}
```

A layer added this way also gets the SharedKernel package restrictions (`SharedKernelPackageRestrictions`, which name
only the conventional layers): those of the conventional layers at its tier. The `Bot` above, at tier 4, may use what
Web may use; a layer at tier 3 is restricted like Infrastructure and Presentation together; one at a tier without a
conventional layer, like the nearest tier's (the inner one on a tie). A failure says where the rule came from
(`Bot → Repository: … (restricted like Web; …)`). Choose the layer yourself with `PackageRestrictionsLike`:

```csharp
protected override IReadOnlyDictionary<string, string> PackageRestrictionsLike
    => new Dictionary<string, string> { ["Client"] = Layers.Infrastructure };
```

A custom layer that an overridden `SharedKernelPackageRestrictions` already names is left as configured there (unless
`PackageRestrictionsLike` maps it), so an override that adds it by hand keeps working; it is no longer needed.

To check assemblies that aren't named `<Root>.<Layer>`, pass them to the base's constructor
(`ConventionalLayerDependencyTests(IReadOnlyDictionary<string, Assembly> layerAssemblies)`, also on
`ConventionalApplicationTests` and `BaseArchitectureTest`).

## Handlers don't send requests

`ConventionalApplicationTests.Handlers_Should_NotDependOnSenderOrMediator` fails for a mediator request handler that
depends on `ISender` or `IMediator`: a constructor parameter (a primary constructor's too), a field or a property, its
base classes' included, of either type, of anything that is one (the mediator itself, an interface deriving from them),
or of one wrapped (`Lazy<ISender>`, `Func<IMediator>`, an array). The failure names each, by layer:

```text
Infrastructure: Titan.Shard.Infrastructure.Sync.SyncShardCommandHandler → constructor parameter 'sender' (ISender)
```

A request handler is a type implementing `ICommandHandler<>`, `ICommandHandler<,>`, `IQueryHandler<,>`,
`IRequestHandler<,>`, `IValueTaskRequestHandler<,>` or `IStreamRequestHandler<,>`, or a scatter-gather request handler
(`IScatterGatherRequestHandler<,,,>`, `IStreamingScatterGatherRequestHandler<,,,>`), which is sent like any request.

Why: a request sent from inside a handler hides a workflow in the pipeline. The inner request runs the behaviors again
inside the outer one (logging, validation, a second unit of work and transaction, caching), its failure has to be
mapped back by hand, and the use case is no longer readable in one place. Only the entry points send: endpoints,
Quartz command jobs, bus consumers, UI handlers (a Discord command, an autocomplete). A handler that needs another use
case's work does it through that work's abstractions (a repository, a domain service, a client), or the entry point
sends both requests.

What the rule allows:

- **`IPublisher`**: publishing a notification (a domain event) isn't sending a request.
- **Integration event handlers** (`IIntegrationEventHandler<>`), scatter-gather event handlers
  (`IScatterGatherHandler<,,>`) and request responders (`IRequestResponder<,>`): they are bus consumers, entry points
  of their own, so they may send. So may notification handlers (`INotificationHandler<>`, `IDomainEventHandler<>`):
  the rule is about request handlers only.
- **Pipeline behaviors and validators**: they aren't request handlers; their own rules
  ([below](#nothing-else-in-the-pipeline-sends)) keep them from sending too.
- **A nested type**: it is a type of its own. A handler isn't failed for what a type nested in it holds (and a handler
  nested in a static class is checked like any other).

Every layer assembly is checked, not only Application: a handler can live in Infrastructure (a scatter-gather request
handler) or in any assembly the mediator scans. The rule has no allow-list; a service that must keep a sending handler
for now skips the test with the reason, as above, until it is moved.

## Handlers don't take handlers; feature steps don't send

Two more facts of `ConventionalApplicationTests`, over the same layer assemblies as the sender rule:

- **`Handlers_Should_NotDependOnOtherHandlers`**: no request handler's constructor takes another handler: a handler
  interface (`IRequestHandler<,>`, `ICommandHandler<>`, `ICommandHandler<,>`, `IQueryHandler<,>`, ...), a handler
  class, or an `IEnumerable<>`, `Lazy<>`, `Func<>` or array of one. A handler's own `ILogger<THandler>` (a generic
  argument, not a dependency) is fine. A use case another needs moves into a feature step (`IFeatureStep`, Mediator)
  that both inject. Integration event handlers and pipeline behaviors aren't request handlers, so they aren't checked.

  ```text
  Application: Titan.Oracle.Application.Features.Oracles.UpdateOracle.UpdateOracleCommandHandler → constructor parameter 'guilds' (ICommandHandler<UpdateGuildsCommand>)
  ```

- **`FeatureSteps_Should_BeInternalSealed_AndNotDependOnSenderMediatorOrHandlers`**: every non-abstract class
  implementing `IFeatureStep` is internal (not visible outside its assembly) and sealed, and has no constructor
  parameter, field or property of `ISender` or `IMediator` (also wrapped) and no constructor parameter that is a
  request handler. `IPublisher` is allowed, as for handlers.

  ```text
  Application: Titan.Oracle.Application.Features.Guilds.UpdateGuilds.GuildsUpdate → is not sealed
  ```

## Nothing else in the pipeline sends

Whatever runs inside the mediator pipeline, around a request's handler, doesn't send requests either: a request sent
from there runs a pipeline inside the pipeline. Two facts of `ConventionalApplicationTests`, over every layer assembly,
with the sender rule's detection (a constructor parameter, field or property of `ISender` or `IMediator`, also wrapped:
`Lazy<>`, `Func<>`, `IEnumerable<>`, an array; `IPublisher` is allowed):

- **`Validators_Should_NotDependOnSenderOrMediator`**: every non-abstract FluentValidation validator (a class
  implementing `IValidator<T>`, an `AbstractValidator<T>` included). FluentValidation is matched by its full type name,
  so this package takes no dependency on it. An existence check ("the guild exists", "the player is registered") is a
  use case's work: it belongs in the handler or a feature step (`IFeatureStep`), not the validator, which checks the
  request's own shape.

  ```text
  Application: Titan.Discord.Application.Features.Guilds.LinkGuild.LinkGuildCommandValidator → constructor parameter 'sender' (ISender)
  ```

- **`Behaviors_Should_NotDependOnSenderOrMediator`**: every non-abstract pipeline behavior of the service
  (`IPipelineBehavior<,>`, the value-task, request and stream behaviors) and request pre- and post-processor.
  SharedKernel's own behaviors aren't in the service's layer assemblies, so they aren't checked.

## Configuration is read at registration

`ConventionalConfigurationTests.Types_Should_NotTakeIConfigurationInAConstructor` fails for a class with a constructor
(of any visibility) that takes `IConfiguration`, or anything implementing it (`IConfigurationSection`,
`IConfigurationRoot`, `ConfigurationManager`), in any layer assembly:

```text
Infrastructure: Titan.Shard.Infrastructure.SwgohApiClient → constructor parameter 'configuration' (IConfiguration)
```

A service reads configuration where it registers (`Program`, the `Add*` registration extensions) and binds it to
options validated at start-up (`AddOptions<T>().BindConfiguration(…).ValidateOnStart()`), which its classes take as
`IOptions<T>`: a missing or invalid setting then fails the start, not the first request that reads it, and a test
hands a class its options without building a configuration. Only constructors are checked: a registration extension
method taking `IConfiguration` as a parameter is where configuration belongs. The generated `Program` class of a
top-level program is left out.

## Modules keep to their boundaries

`ConventionalModuleTests` (5.1.0) checks an app of modules (the Web package's `AddModules`, see its README,
"Modules"). It isn't found by layer: give it the app's modules and the assemblies their types are in, and, for the
container rule, the app's registrations:

```csharp
public sealed class ModuleTests : ConventionalModuleTests
{
    protected override ModuleScope Modules { get; } = new([new OrdersModule(), new BillingModule()]);

    protected override IReadOnlyCollection<Assembly> Assemblies { get; } =
        [typeof(OrdersModule).Assembly, typeof(PlaceOrderCommand).Assembly];

    protected override IServiceCollection? AppServices()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddShop();                // the host's own registration: its modules, mediator, bus
        return builder.Services;
    }
}
```

- **`Modules_Should_ReachAnotherModuleOnlyThroughItsPublicSurface`**: a type of one module depends on another module's
  types only in its public surface, the namespaces `<module namespace>.Contracts` (`PublicSurface` changes the names):
  its integration events, what it offers others.
- **`Modules_Should_NotReferenceAnotherModulesDbContext`**: no module references another module's `DbContext`, not even
  one in its contracts. Modules don't share data or a transaction: one tells another through integration events.
- **`AppContainer_Should_HoldOnlyItsModulesHandlersAndConsumers`**: every request and notification handler, integration
  event handler and bus message handler (a saga's included) of the app's own types in the registrations is owned by a
  listed module. Skipped without `AppServices()`.

```text
Shop.Shipping.Application.ShipOrderCommandHandler → reaches module 'Orders' beyond its public surface
```

A type no listed module owns (shared code, the host's own) isn't checked by the first two.

## Test projects follow what they test

`ConventionalTestLayoutTests` reads the app's test assemblies (`<App>.*`, a name that ends in `Tests`) and the
assemblies they test. Reference each test project from the architecture-test project; one that isn't referenced isn't
checked. It reads the types only, so a type's folder is its namespace below its project's; a test of a class whose
namespace isn't its project's (a message contract named as its publisher's) may lie in any folder but the root.

- **`UnitTests_Should_LieInTheFolderOfTheClassTheyTest`**: a test class of a `*.UnitTests` (or `*.Tests`) project is
  named `<Class>Tests` or `<Class><Aspect>Tests` and lies in the same folder below its test project as the class below
  its own: `Shop.Domain/Features/Orders/Entities/Order.cs` is tested by
  `Shop.Domain.UnitTests/Features/Orders/Entities/OrderTests.cs`. The class is the one with the longest name the test's
  own name starts with (of whole words, an interface with or without its `I`), in the project the test project is named
  after or one its code uses. A test of several classes together carries the name of the one it starts from.
- **`OtherTests_Should_LieInTheFolderOfWhatTheyTest`**: a test class of any other test project that is named after a
  request or its use case (`CreateOrderCommandTests`, `CreateOrderTests`) lies in the request's folder,
  `Features/<Aggregate>/<UseCase>` (one of a class that only starts like it, `CreateOrderRepositoryTests`, doesn't);
  the others lie in a folder named after their subject, and only a test of a class in a project's root
  (`ProgramTests`) in the root.
- **`TestCode_Should_LieInAFolderNamedByItsPurpose`**: a type that isn't a test class lies neither in the root nor in
  a folder of `CatchAllFolders` (`Shared`, `Common`, `Helpers`, `Utils`, `Support`, ...); a folder the tested project
  has too is fine.

```text
Shop.Domain.UnitTests.OrderTests → tests Shop.Domain.Features.Orders.Entities.Order, so it belongs in Features/Orders/Entities
```

A class that has to keep a place or a name of its own is listed with the reason; `LeftOut_Should_NameOnlyClassesThatBreakTheRule`
fails for one that no longer needs it:

```csharp
public sealed class TestLayoutTests : ConventionalTestLayoutTests
{
    protected override IReadOnlyDictionary<Type, string> LeftOut { get; } = new Dictionary<Type, string>
    {
        [typeof(ProtoContractTests)] = "It tests the .proto's contracts as a whole, no class of them.",
    };
}
```

## Every endpoint says who may call it

`ConventionalEndpointAccessTests` reads the endpoints of the app itself, so one a package or the framework maps is
checked too. The architecture-test project references the host project and Web:

```csharp
public sealed class EndpointAccessTests : ConventionalEndpointAccessTests
{
    protected override IReadOnlyCollection<string> OpenEndpoints { get; } =
        ["GET /opening-hours", "GET /openapi/{documentName}.json", "GET /health", "GET /health/live", "GET /health/ready"];

    protected override async Task<IReadOnlyList<EndpointAccess>> EndpointsAsync()
    {
        await using var app = ShopApp.Build([]);      // what the host's own Program builds, not started
        return await app.GetEndpointAccessAsync();    // Web
    }
}
```

An app whose `Program` has no such method is read as it runs in the tests, where a `WebApplicationFactory` starts it:
`factory.Services.GetEndpointAccessAsync()`.

- **`Endpoints_Should_SayWhoMayCallThem`**: each endpoint names a permission (`RequirePermission`), a policy or a role,
  or is open on purpose (`AllowAnonymous`).
- **`OpenEndpoints_Should_BeListed`**: an open one is in `OpenEndpoints`, so opening one is a line somebody reviews.
- **`SignedInEndpoints_Should_BeListed`**: one that wants a login and nothing more is in `SignedInEndpoints`.
- **`Lists_Should_NameOnlyEndpointsThatAreSo`**: what is no longer open, or gone, leaves the list.

```text
DELETE /orders/{id} → doesn't say who may call it: RequirePermission(...), or AllowAnonymous() and a place in OpenEndpoints
```

An endpoint goes by its methods and route pattern (`ANY` when it takes every method), as in the log and the metric of
Web's `AddEndpointPermissions`. An app without endpoints fails: nothing was checked.

## Sample project

`samples/Resrcify.SharedKernel.WebApiExample/tests/Resrcify.SharedKernel.WebApiExample.ArchitectureTests` in the
repository.
