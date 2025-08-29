using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RankMonkey.Services;
using RankMonkey.Shared.Models;

namespace RankMonkey.Controllers;

[Authorize]
[ApiController]
[Route("api/metrics")]
public class MetricsController(MetricsService metricsService) : ControllerBase
{
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateMetricsRequest request)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var metrics = await metricsService.UpdateAsync(userId, request);

        return Ok(metrics);
    }

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var metricsDto = await metricsService.GetAsync(userId);
        return Ok(metricsDto);
    }
}