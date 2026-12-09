using System;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.UnitOfWork.UnitTests.Models;

// Single-value value objects written as readonly record structs, opted in by the interface alone.

internal readonly record struct StructCode
    : ISingleValueObject<StructCode, string>
{
    public const int MaxLength = 10;

    public string Value { get; }

    private StructCode(string value)
        => Value = value;

    public static Result<StructCode> Create(string value)
        => !string.IsNullOrEmpty(value) && value.StartsWith('C', StringComparison.Ordinal)
            ? Result.Success(new StructCode(value))
            : Result.Failure<StructCode>(Error.Validation("StructCode.Invalid", $"'{value}' is not a code."));
}

internal readonly record struct StructLevel
    : ISingleValueObject<StructLevel, int>
{
    public int Value { get; }

    private StructLevel(int value)
        => Value = value;

    public static Result<StructLevel> Create(int value)
        => value is >= 1 and <= 85
            ? Result.Success(new StructLevel(value))
            : Result.Failure<StructLevel>(Error.Validation("StructLevel.OutOfRange", $"{value} is not a level."));
}

internal readonly record struct StructTicketId
    : ISingleValueObject<StructTicketId, Guid>
{
    public Guid Value { get; }

    private StructTicketId(Guid value)
        => Value = value;

    public static Result<StructTicketId> Create(Guid value)
        => value != Guid.Empty
            ? Result.Success(new StructTicketId(value))
            : Result.Failure<StructTicketId>(Error.Validation("StructTicketId.Empty", "The ticket id is empty."));
}

/// <summary>A struct key, a required struct, nullable structs and a struct foreign key.</summary>
internal sealed class StructVoTicket(
    StructTicketId id,
    StructCode code,
    StructLevel level)
{
    public StructTicketId Id { get; private set; } = id;
    public StructCode Code { get; set; } = code;
    public StructLevel Level { get; set; } = level;
    public StructLevel? FormerLevel { get; set; }
    public StructCode? Alias { get; set; }
    public StructTicketId? ParentId { get; set; }
}
