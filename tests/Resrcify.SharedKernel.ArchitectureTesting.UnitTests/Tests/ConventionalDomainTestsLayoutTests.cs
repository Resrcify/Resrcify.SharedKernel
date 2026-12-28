using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Resrcify.SharedKernel.ArchitectureTesting.Layering;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Errors;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Generated;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Misplaced;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.Entities;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.Enums;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.Events;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.ValueObjects;
using Shouldly;
using Xunit;
using Invoice = Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Misplaced.Entities.Invoice;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests;

/// <summary>
/// The domain layout rules of <see cref="ConventionalDomainTests"/> on this test assembly, standing in for a service's
/// Domain layer: each misplaced sample (<c>SampleDomain.Misplaced</c>) is named with what breaks the rule, and none of
/// the placed ones (<c>SampleDomain.Orders</c>, <c>SampleDomain.Errors</c>) is.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ConventionalDomainTestsLayoutTests
{
    private static Assembly WithSamples
        => typeof(Order).Assembly;

    public static TheoryData<string, Type, string, Type> Rules => new()
    {
        { nameof(ConventionalDomainTests.ValueObjects_Should_BeInAValueObjectsFolder), typeof(Price), "a value object outside a ValueObjects folder", typeof(Money) },
        { nameof(ConventionalDomainTests.ValueObjects_Should_BeInAValueObjectsFolder), typeof(Discount), "a value object outside a ValueObjects folder", typeof(Quantity) },
        { nameof(ConventionalDomainTests.ValueObjects_Should_BeInAValueObjectsFolder), typeof(Weight), "a value object outside a ValueObjects folder", typeof(Sku) },
        { nameof(ConventionalDomainTests.ValueObjects_Should_BeInAValueObjectsFolder), typeof(Coupon), "a value object outside a ValueObjects folder", typeof(Barcode) },
        { nameof(ConventionalDomainTests.ValueObjectStructs_Should_BeReadOnly), typeof(Weight), "a value object struct that isn't readonly", typeof(Quantity) },
        { nameof(ConventionalDomainTests.ValueObjectStructs_Should_BeEquatable), typeof(Weight), "a value object struct that doesn't implement IEquatable of itself", typeof(Sku) },
        { nameof(ConventionalDomainTests.Enums_Should_BeInAnEnumsFolder), typeof(InvoiceStatus), "an enum outside a Enums folder", typeof(OrderStatus) },
        { nameof(ConventionalDomainTests.DomainEvents_Should_BeInAnEventsFolder), typeof(InvoiceSentEvent), "a domain event outside a Events folder", typeof(OrderPlacedEvent) },
        { nameof(ConventionalDomainTests.ChildEntities_Should_BeInAnEntitiesFolder), typeof(InvoiceLine), "an entity that isn't an aggregate root outside a Entities folder", typeof(OrderLine) },
        { nameof(ConventionalDomainTests.AggregateRoots_Should_NotBeInARoleFolder), typeof(Invoice), "an aggregate root in Entities", typeof(Order) },
        { nameof(ConventionalDomainTests.Errors_Should_BeInAnErrorsFolder), typeof(InvoiceErrors), "declares errors outside an Errors folder", typeof(OrderErrors) },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void ALayoutRule_Should_NameTheMisplacedType_AndNotThePlacedOne(string rule, Type misplaced, string violation, Type placed)
    {
        ArgumentNullException.ThrowIfNull(misplaced);
        ArgumentNullException.ThrowIfNull(placed);
        var rules = new DomainLayerTests(WithSamples);

        var failure = Should.Throw<ShouldAssertException>(() => Run(rules, rule));

        failure.Message.ShouldContain($"{Layers.Domain}: {misplaced.FullName} → {violation}");
        failure.Message.ShouldNotContain($"{placed.FullName} →");
    }

    [Fact]
    public void TheErrorsRule_Should_ReadANestedCatalogue_InItsOuterTypesFolder()
    {
        var rules = new DomainLayerTests(WithSamples);

        var failure = Should.Throw<ShouldAssertException>(rules.Errors_Should_BeInAnErrorsFolder);

        failure.Message.ShouldNotContain(typeof(OrderErrors.Lines).FullName!);
    }

    [Fact]
    public void TheLayoutRules_Should_LeaveOutGeneratedCode_MarkedOrLeftOutByIsLaidOut()
    {
        var rules = new DomainLayerTests(WithSamples);

        var failure = Should.Throw<ShouldAssertException>(rules.Enums_Should_BeInAnEnumsFolder);

        failure.Message.ShouldNotContain(typeof(MarkedGenerated).FullName!);
        failure.Message.ShouldNotContain(typeof(FromAProto).FullName!);
        failure.Message.ShouldContain(typeof(InvoiceStatus).FullName!);
    }

    private static void Run(DomainLayerTests rules, string rule)
    {
        try
        {
            typeof(ConventionalDomainTests).GetMethod(rule)!.Invoke(rules, null);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }
    }

    private sealed class DomainLayerTests(
        Assembly domainAssembly)
        : ConventionalDomainTests(new Dictionary<string, Assembly> { [Layers.Domain] = domainAssembly })
    {
        protected override bool IsLaidOut(Type type)
            => type != typeof(FromAProto);
    }
}
