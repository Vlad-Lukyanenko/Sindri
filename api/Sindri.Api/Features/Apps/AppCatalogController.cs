using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Apps;

[Authorize]
[ApiController]
[Route("api/app-catalog")]
public class AppCatalogController : ControllerBase
{
    [HttpGet]
    public ActionResult<IReadOnlyList<CatalogAppTemplate>> List()
    {
        return Ok(AppCatalogRegistry.GetAll());
    }
}
