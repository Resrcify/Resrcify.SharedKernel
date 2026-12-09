using System;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Web.Endpoints;

/// <summary>
/// The errors SharedKernel answers a request that couldn't be bound with, for an endpoint filter that checks a value
/// itself and should answer exactly as the binder does.
/// </summary>
/// <example>
/// A value that binds as a string but isn't a war id, answered as a <c>Guid</c> parameter that failed to bind is:
/// <code>
/// .AddEndpointFilter(static async (context, next) =&gt;
///     Guid.TryParse(context.GetArgument&lt;string?&gt;(0), out _)
///         ? await next(context)
///         : Result.Failure(RequestErrors.InvalidParameter("warId")).ToProblemDetails())
/// </code>
/// </example>
public static class RequestErrors
{
    /// <summary>
    /// A parameter whose value isn't valid (one ASP.NET Core failed to bind): a <see cref="ErrorType.Validation"/>
    /// error coded with the parameter's name, its message <c>The value of parameter "&lt;name&gt;" is not valid.</c>
    /// Answered with a 400.
    /// </summary>
    /// <param name="name">The parameter's name, as the endpoint names it (<c>warId</c>).</param>
    public static Error InvalidParameter(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Error.Validation(
            name,
            $"The value of parameter \"{name}\" is not valid.");
    }
}
