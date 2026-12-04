using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Rebus.Handlers;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.MessageBus.Extensions;
using Resrcify.SharedKernel.MessageBus.PublishSubscribe;
using Resrcify.SharedKernel.MessageBus.UnitTests.Modules.Archive;
using Resrcify.SharedKernel.MessageBus.UnitTests.Modules.Ledger;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.Modules;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleConsumersTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddEventHandlers_InAnAppWithModules_RegistersAndSubscribesItsModulesHandlersOnly(bool mediatorFirst)
    {
        var services = new ServiceCollection();
        services.AddModuleScope(new ModuleScope([new LedgerModule()]));
        if (mediatorFirst)
            services.AddMediator(config => config.RegisterServicesFromAssemblies(typeof(ModuleConsumersTests).Assembly));
        services.AddMessageBus(bus => bus.UseInMemory().AddEventHandlers());
        if (!mediatorFirst)
            services.AddMediator(config => config.RegisterServicesFromAssemblies(typeof(ModuleConsumersTests).Assembly));

        ImplementationsOf(services, typeof(IIntegrationEventHandler<AccountOpened>)).ShouldBe([typeof(LedgerAccountOpenedHandler)]);
        ImplementationsOf(services, typeof(IIntegrationEventHandler<AccountClosed>)).ShouldBeEmpty();
        services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(IHandleMessages<AccountClosed>));
        SubscribedEvents(services).ShouldContain(typeof(AccountOpened));
        SubscribedEvents(services).ShouldNotContain(typeof(AccountClosed));
    }

    [Fact]
    public void AddEventHandlers_WithoutModules_RegistersEveryHandler()
    {
        var services = new ServiceCollection();

        services.AddMessageBus(bus => bus.UseInMemory().AddEventHandlers(typeof(ModuleConsumersTests).Assembly));

        ImplementationsOf(services, typeof(IIntegrationEventHandler<AccountOpened>))
            .ShouldBe([typeof(LedgerAccountOpenedHandler), typeof(ArchiveAccountOpenedHandler)], ignoreOrder: true);
        SubscribedEvents(services).ShouldContain(typeof(AccountClosed));
    }

    private static List<Type?> ImplementationsOf(
        IServiceCollection services,
        Type serviceType)
        => [.. services
            .Where(descriptor => descriptor.ServiceType == serviceType)
            .Select(descriptor => descriptor.ImplementationType)];

    private static List<Type> SubscribedEvents(IServiceCollection services)
        => [.. services
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<SubscribedEvent>()
            .Select(subscribed => subscribed.EventType)];

    private sealed class LedgerModule
        : IAppModule
    {
        public string Name => "Ledger";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(LedgerAccountOpenedHandler).Namespace!];
    }
}
