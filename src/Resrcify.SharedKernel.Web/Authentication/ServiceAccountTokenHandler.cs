using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// Signs a client's calls in as the service account: the bearer token from <see cref="ServiceAccountTokens"/> on each
/// request. When Identity gives no token, the call is not sent: it is answered here with a 503 whose problem details
/// carry <see cref="ErrorCodes.ServiceAccount.SignInFailed"/> (read by <c>ToResultAsync</c> as that error). A 401 from
/// the service called forgets the token, so the next call asks for a new one (the call itself is not retried).
/// </summary>
internal sealed class ServiceAccountTokenHandler(
    ServiceAccountTokens tokens)
    : DelegatingHandler
{
    private const string ProblemJson = "application/problem+json";

    private static readonly JsonSerializerOptions Json = HttpResponseMessageExtensions.CreateJsonOptions();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var token = await tokens.GetAsync(cancellationToken);
        if (token.IsFailure)
            return SignInFailed(request);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            tokens.Forget(token.Value);
        return response;
    }

    private static HttpResponseMessage SignInFailed(HttpRequestMessage request)
    {
        var problem = new
        {
            status = (int)HttpStatusCode.ServiceUnavailable,
            title = "The service account could not sign in",
            errors = new[]
            {
                new Error(
                    ErrorCodes.ServiceAccount.SignInFailed,
                    "Identity gave the service account no token.",
                    ErrorType.ExternalFailure),
            },
        };
        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            RequestMessage = request,
            Content = new StringContent(JsonSerializer.Serialize(problem, Json), Encoding.UTF8, ProblemJson),
        };
    }
}
