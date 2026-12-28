namespace Resrcify.SharedKernel.IntegrationTesting.Authentication;

/// <summary>
/// The test authentication scheme's name and headers (<c>AddTestAuthentication</c>): a request names its user in
/// <see cref="UserHeader"/> and adds roles, permissions and other claims in the others. <see cref="TestUser"/> writes them.
/// </summary>
public static class TestAuthentication
{
    /// <summary>The scheme's name.</summary>
    public const string SchemeName = "Test";

    /// <summary>
    /// The user's id: signs the request in as that user (<c>NameIdentifier</c>, <c>sub</c> and <c>Name</c> claims, so
    /// <c>GetUserId</c> reads it). Without it the request is anonymous.
    /// </summary>
    public const string UserHeader = "X-Test-User";

    /// <summary>A role the user has (a role claim); several in one comma-separated header, or several headers.</summary>
    public const string RoleHeader = "X-Test-Role";

    /// <summary>
    /// A permission the user has (a <see cref="TestAuthenticationOptions.PermissionClaimType"/> claim); several in one
    /// comma-separated header, or several headers.
    /// </summary>
    public const string PermissionHeader = "X-Test-Permission";

    /// <summary>Any other claim, as <c>type=value</c> (e.g. <c>department=sales</c>); several comma-separated, or several headers.</summary>
    public const string ClaimHeader = "X-Test-Claim";

    /// <summary>The subject claim the user's id is also given as, as a JWT's <c>sub</c>.</summary>
    public const string SubjectClaim = "sub";
}
