using boot_portal.Services;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace boot_portal.Controllers;

[ApiController]
[Route("api/donations/v1/256foundation")]
public sealed class FoundationDonationController(
    FoundationDonationTelemetry telemetry, DashboardReadModelService dashboard) : ControllerBase
{
    [EnableCors("foundation-website")]
    [EnableRateLimiting("dashboard-read")]
    [HttpGet]
    public IActionResult Get()
    {
        if (!telemetry.Enabled)
            return NotFound();

        // Include Origin even when absent, so shared caches don't defeat the origin policy.
        Response.Headers.Vary = "Origin";
        Response.Headers.CacheControl = "public, max-age=30";
        return Ok(new
        {
            schemaVersion = 1,
            scope = "main-hosted-sv2",
            payout = dashboard.BuildAddress(FoundationDonationTelemetry.Address),
            telemetry = telemetry.Read()
        });
    }
}
