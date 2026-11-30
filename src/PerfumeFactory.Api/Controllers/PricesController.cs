using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PricesController : ControllerBase
{
    private readonly PriceService _prices;
    public PricesController(PriceService prices) => _prices = prices;

    [HttpGet]
    public async Task<List<PriceResponse>> List() => await _prices.ListAsync();

    [HttpGet("{id:int}/history")]
    public async Task<ActionResult<List<PriceResponse>>> History(int id) => await _prices.HistoryAsync(id);

    [HttpPost]
    public async Task<ActionResult<PriceResponse>> Create(PriceRequest r) => Ok(await _prices.CreateAsync(r));

    /// <summary>A change makes a new version; the old one stays as history.</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<PriceResponse>> Update(int id, PriceRequest r) => Ok(await _prices.UpdateAsync(id, r));

    [HttpPost("{id:int}/remove")]
    public async Task<ActionResult> Remove(int id)
    {
        await _prices.RemoveAsync(id);
        return Ok();
    }

    [HttpPost("{id:int}/create-item")]
    public async Task<ActionResult<PriceResponse>> CreateItem(int id, [FromBody] CreateItemFromPriceRequest? req = null) => Ok(await _prices.CreateItemAsync(id, req));

}
