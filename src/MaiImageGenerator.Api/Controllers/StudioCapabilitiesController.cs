using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/assistant/capabilities")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudioCapabilitiesController(IHttpContextAccessor context) : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => string.IsNullOrWhiteSpace(context.GetUserId()) ? Unauthorized() :
        Ok(new { comicsOnly = false, canSeeImages = false });
}
