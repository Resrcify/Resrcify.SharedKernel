using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.ArchitectureTesting.TestLayout;

/// <summary>
/// Finds what a test class tests by its name: the type with the longest name the test's own starts with, whole words
/// only (<c>OrderLineDiscountTests</c> tests <c>OrderLine</c>, not <c>Order</c>).
/// </summary>
internal sealed class TestSubjects
{
    private static readonly string[] RequestSuffixes = ["Command", "Query", "Request"];

    private readonly ILookup<string, Type> _types;

    private readonly ILookup<string, Type> _requests;

    public TestSubjects(IEnumerable<Assembly> testedAssemblies)
    {
        var types = testedAssemblies
            .SelectMany(TypeFolders.TypesOf)
            .ToArray();
        _types = ByName(types, TypeNamesOf);
        _requests = ByName(types.Where(IsRequest), RequestNamesOf);
    }

    /// <summary>The types with the longest name <paramref name="subject"/> starts with: several when features or projects share the name.</summary>
    public IReadOnlyList<Type> TypesOf(string subject)
        => LongestStartIn(_types, subject).Types;

    /// <summary>
    /// The same for the mediator's requests, by their name (<c>CreateOrderCommand</c>) or their use case's
    /// (<c>CreateOrder</c>). None when the subject is a class that only starts like a request: a test of
    /// <c>OrderStateRepository</c> doesn't send <c>OrderStateQuery</c>.
    /// </summary>
    public IReadOnlyList<Type> RequestsOf(string subject)
    {
        var (request, requests) = LongestStartIn(_requests, subject);
        var (closest, types) = LongestStartIn(_types, subject);

        return closest.Length > request.Length && !types.Any(type => IsAPartOfAUseCase(type, requests))
            ? []
            : requests;
    }

    /// <summary>The endpoint that sends a request, or what lies in the request's folder: its handler, its validator.</summary>
    private static bool IsAPartOfAUseCase(
        Type type,
        Type[] requests)
        => type.Name.EndsWith("Endpoint", StringComparison.Ordinal)
            || requests.Any(request => request.Namespace == type.Namespace);

    private static ILookup<string, Type> ByName(
        IEnumerable<Type> types,
        Func<Type, IEnumerable<string>> namesOf)
        => types
            .SelectMany(type => namesOf(type).Select(name => (Name: name, Type: type)))
            .ToLookup(named => named.Name, named => named.Type, StringComparer.Ordinal);

    private static (string Start, Type[] Types) LongestStartIn(
        ILookup<string, Type> types,
        string subject)
        => WordStartsOf(subject)
            .Select(start => (start, types[start].ToArray()))
            .FirstOrDefault(found => found.Item2.Length > 0, (string.Empty, []));

    /// <summary>What <paramref name="subject"/> starts with, whole words only, the longest first.</summary>
    private static IEnumerable<string> WordStartsOf(string subject)
    {
        for (var length = subject.Length; length > 0; length--)
        {
            if (length == subject.Length || !char.IsLower(subject[length]))
                yield return subject[..length];
        }
    }

    /// <summary>A type's name; an interface's also without its <c>I</c>, as its tests are named.</summary>
    private static IEnumerable<string> TypeNamesOf(Type type)
    {
        var name = NameOf(type);
        yield return name;

        if (type.IsInterface && name.Length > 2 && name[0] == 'I' && char.IsUpper(name[1]))
            yield return name[1..];
    }

    private static IEnumerable<string> RequestNamesOf(Type type)
    {
        var name = NameOf(type);
        yield return name;

        var suffix = Array.Find(
            RequestSuffixes,
            ending => name.Length > ending.Length && name.EndsWith(ending, StringComparison.Ordinal));
        if (suffix is not null)
            yield return name[..^suffix.Length];
    }

    private static string NameOf(Type type)
        => type.Name.Split('`')[0];

    private static bool IsRequest(Type type)
        => type is { IsInterface: false, IsAbstract: false }
            && type
                .GetInterfaces()
                .Where(contract => contract.IsGenericType)
                .Select(contract => contract.GetGenericTypeDefinition())
                .Any(contract => contract == typeof(IRequest<>) || contract == typeof(IStreamRequest<>));
}
