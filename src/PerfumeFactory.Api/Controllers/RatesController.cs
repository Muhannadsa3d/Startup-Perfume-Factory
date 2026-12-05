using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class RatesController : ControllerBase
{
    private readonly RateService _rates;
    public RatesController(RateService rates) => _rates = rates;

    /// <summary>Today's rates for a base currency, from the stored copy when we already have today's.</summary>
    [HttpGet]
    public Task<RateTable> Get([FromQuery] string baseCurrency) => _rates.GetAsync(baseCurrency, false);

    /// <summary>Fetch now, even if today's copy is already stored (the refresh button).</summary>
    [HttpPost("refresh")]
    public Task<RateTable> Refresh([FromQuery] string baseCurrency) => _rates.GetAsync(baseCurrency, true);
}
