using System;
using System.Collections.Generic;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Results.Primitives;

// The domain the layout rules are tested on: Orders keeps the layout (none of its types may be named), Misplaced breaks
// it (each must be).
#pragma warning disable IDE0130 // Namespace does not match folder structure: the folders are what the rules read.
#pragma warning disable CA1812 // Never instantiated: only their types are read.
#pragma warning disable IDE0051 // Unused constructors: only their types are read.

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders
{
    internal sealed class Order : AggregateRoot<Guid>
    {
        private Order(Guid id)
            : base(id)
        {
        }
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.Entities
{
    internal sealed class OrderLine : Entity<Guid>
    {
        private OrderLine(Guid id)
            : base(id)
        {
        }
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.ValueObjects
{
    internal sealed class Money : ValueObject
    {
        public override IEnumerable<object> GetAtomicValues()
        {
            yield return 0;
        }
    }

    internal readonly record struct Quantity(int Value) : IValueObject;

    internal readonly record struct Sku : ISingleValueObject<Sku, string>
    {
        public string Value { get; }

        private Sku(string value)
            => Value = value;

        public static Result<Sku> Create(string value)
            => Result.Success(new Sku(value));
    }

    internal sealed class Barcode
        : SingleValueObject<Barcode, string>,
        ISingleValueObject<Barcode, string>
    {
        public string Value { get; }

        private Barcode(string value)
            => Value = value;

        public static Result<Barcode> Create(string value)
            => Result.Success(new Barcode(value));
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.Enums
{
    internal enum OrderStatus
    {
        Placed,
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Orders.Events
{
    internal sealed record OrderPlacedEvent(Guid Id) : DomainEvent(Id);
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Errors
{
    internal static class OrderErrors
    {
        public static readonly Error NotFound = Error.NotFound("Order.NotFound", "No such order.");

        internal static class Lines
        {
            public static readonly Func<int, Error> Missing = line => Error.NotFound("Order.Line", $"No line {line}.");
        }
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Generated
{
    // Out of the layout rules: marked as generated code, or left out by the rules' IsLaidOut (as a .proto's contracts).
    [System.CodeDom.Compiler.GeneratedCode("sample-tool", "1.0")]
    internal enum MarkedGenerated
    {
        One,
    }

    internal enum FromAProto
    {
        One,
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Misplaced.Entities
{
    internal sealed class Invoice : AggregateRoot<Guid>
    {
        private Invoice(Guid id)
            : base(id)
        {
        }
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleDomain.Misplaced
{
    internal sealed class InvoiceLine : Entity<Guid>
    {
        private InvoiceLine(Guid id)
            : base(id)
        {
        }
    }

    internal sealed class Price : ValueObject
    {
        public override IEnumerable<object> GetAtomicValues()
        {
            yield return 0;
        }
    }

    internal readonly record struct Discount(int Percent) : IValueObject;

    internal sealed class Coupon
        : SingleValueObject<Coupon, string>,
        ISingleValueObject<Coupon, string>
    {
        public string Value { get; }

        private Coupon(string value)
            => Value = value;

        public static Result<Coupon> Create(string value)
            => Result.Success(new Coupon(value));
    }

    // Neither readonly nor equatable: every value object struct rule names it.
    internal struct Weight : IValueObject
    {
        public int Grams { get; set; }
    }

    internal enum InvoiceStatus
    {
        Open,
    }

    internal sealed record InvoiceSentEvent(Guid Id) : DomainEvent(Id);

    internal static class InvoiceErrors
    {
        public static readonly Error Closed = Error.Conflict("Invoice.Closed", "The invoice is closed.");
    }
}

#pragma warning restore CA1812
#pragma warning restore IDE0130
