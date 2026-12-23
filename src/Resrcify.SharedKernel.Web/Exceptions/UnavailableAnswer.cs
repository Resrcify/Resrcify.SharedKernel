using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Resrcify.SharedKernel.Web.Exceptions;

/// <summary>A 503 with <c>Retry-After</c>: the service couldn't answer this time, and another try may get past it.</summary>
internal static class UnavailableAnswer
{
    /// <summary>Answers with <paramref name="problem"/>, its status and title those of a 503.</summary>
    public static async Task WriteAsync(
        HttpContext context,
        IResult problem,
        TimeSpan retryAfter)
    {
        if (problem is ProblemHttpResult { ProblemDetails: { } details })
            ProblemStatus.Set(details, StatusCodes.Status503ServiceUnavailable);

        context.Response.Headers.RetryAfter = SecondsOf(retryAfter).ToString(CultureInfo.InvariantCulture);
        await problem.ExecuteAsync(context);
    }

    private static long SecondsOf(TimeSpan retryAfter)
        => retryAfter <= TimeSpan.Zero
            ? 0
            : (long)Math.Ceiling(retryAfter.TotalSeconds);
}
