using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace Resrcify.SharedKernel.Web.Exceptions;

/// <summary>Gives problem details another status than their errors' type has.</summary>
internal static class ProblemStatus
{
    public static void Set(
        ProblemDetails details,
        int statusCode)
    {
        details.Status = statusCode;
        details.Title = ReasonPhrases.GetReasonPhrase(statusCode);
        details.Type = $"https://www.rfc-editor.org/rfc/rfc9110#status.{statusCode}";
    }
}
