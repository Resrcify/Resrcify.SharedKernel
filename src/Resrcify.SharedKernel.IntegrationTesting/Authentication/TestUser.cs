using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Resrcify.SharedKernel.IntegrationTesting.Authentication;

/// <summary>
/// A user a test signs its requests in as, through the test authentication scheme (<c>AddTestAuthentication</c>): its
/// id, roles, permissions and other claims, written as the scheme's headers (<see cref="TestAuthentication"/>).
/// </summary>
/// <param name="id">The user's id (<c>GetUserId</c> reads it).</param>
/// <example>
/// <code>
/// var admin = new TestUser("admin-1") { Roles = ["Admin"] };
/// var client = host.CreateClient().SignedInAs(admin);
///
/// using var request = new HttpRequestMessage(HttpMethod.Post, "/api/battles/previews")
///     .SignedInAs(new TestUser("user-1") { Permissions = ["sandbox.battlepreview.run"] });
/// </code>
/// </example>
public sealed class TestUser(string id)
{
    /// <summary>The user's id.</summary>
    public string Id { get; } = !string.IsNullOrWhiteSpace(id)
        ? id
        : throw new ArgumentException("A test user needs an id.", nameof(id));

    /// <summary>The roles the user has.</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>The permissions the user has.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Any other claims, each a type and a value (e.g. <c>("scope", "identity")</c>).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Claims { get; init; } = [];

    /// <summary>Writes the user into <paramref name="headers"/>, replacing a user written there before.</summary>
    public void WriteTo(HttpHeaders headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        headers.Remove(TestAuthentication.UserHeader);
        headers.Remove(TestAuthentication.RoleHeader);
        headers.Remove(TestAuthentication.PermissionHeader);
        headers.Remove(TestAuthentication.ClaimHeader);

        headers.Add(TestAuthentication.UserHeader, Id);
        if (Roles.Count > 0)
            headers.Add(TestAuthentication.RoleHeader, Roles);
        if (Permissions.Count > 0)
            headers.Add(TestAuthentication.PermissionHeader, Permissions);
        if (Claims.Count > 0)
            headers.Add(TestAuthentication.ClaimHeader, Claims.Select(claim => $"{claim.Key}={claim.Value}"));
    }
}

/// <summary>Signs a client's or a request's calls in as a <see cref="TestUser"/>.</summary>
public static class TestUserHttpExtensions
{
    /// <summary>Signs every call of <paramref name="client"/> in as <paramref name="user"/>.</summary>
    public static HttpClient SignedInAs(
        this HttpClient client,
        TestUser user)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(user);
        user.WriteTo(client.DefaultRequestHeaders);
        return client;
    }

    /// <summary>Signs <paramref name="request"/> in as <paramref name="user"/>.</summary>
    public static HttpRequestMessage SignedInAs(
        this HttpRequestMessage request,
        TestUser user)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(user);
        user.WriteTo(request.Headers);
        return request;
    }
}
