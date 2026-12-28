using Microsoft.AspNetCore.Mvc;
using Resrcify.SharedKernel.Web.Authorization;

namespace Resrcify.SharedKernel.Web.ComponentTests.Library;

/// <summary>A controller: a permission for all of it, and one more for an action.</summary>
[ApiController]
[Route("members")]
[RequirePermission("members.read")]
internal sealed class MembersController
    : ControllerBase
{
    [HttpGet]
    public IActionResult List()
        => Ok("Ann, Bo");

    [HttpDelete("{id:int}")]
    [RequirePermission("members.write")]
    public IActionResult Remove(int id)
        => Ok($"removed {id}");
}
