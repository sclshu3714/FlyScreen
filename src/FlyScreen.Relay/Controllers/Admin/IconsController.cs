using FlyScreen.Relay.Infrastructure;
using FlyScreen.Ui.Icons;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>控件库图标清单（供管理页渲染图标选择）。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/icons")]
public sealed class IconsController : ControllerBase
{
    [HttpGet]
    public IActionResult List()
    {
        var items = IconCatalog.AllPaths.Select(kv => new
        {
            id = kv.Key,
            path = kv.Value,
            zh = IconLabels.Zh(kv.Key),
            en = IconLabels.En(kv.Key)
        }).OrderBy(x => x.id);

        return Ok(new { icons = items });
    }
}