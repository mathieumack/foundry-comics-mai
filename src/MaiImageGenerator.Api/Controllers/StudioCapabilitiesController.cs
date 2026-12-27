using MaiImageGenerator.Api.Configuration;
using MDev.Dotnet.Azure.ContainerApps.Authentication.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Api.Controllers;

[ApiController]
[Route("api/assistant/capabilities")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudioCapabilitiesController(IHttpContextAccessor context, IOptions<StudioOptions> options) : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => string.IsNullOrWhiteSpace(context.GetUserId()) ? Unauthorized() :
        Ok(new { enabled = options.Value.Enabled, comicsOnly = true, canSeeImages = false });
}
