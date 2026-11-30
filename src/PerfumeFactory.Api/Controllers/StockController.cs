using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class StockController : ControllerBase
{
    private readonly StockService _stock;

    public StockController(StockService stock) => _stock = stock;

    /// <summary>Record stock coming In, going Out, or an Adjustment (stock count). Rejects anything that would make the balance negative.</summary>
    [HttpPost("movements")]
    public async Task<ActionResult<MovementResponse>> CreateMovement(CreateMovementRequest request)
    {
        return Ok(await _stock.CreateMovementAsync(request));
    }

    [HttpPost("movements/{id:long}/update")]
    public async Task<ActionResult<MovementResponse>> UpdateMovement(long id, UpdateMovementRequest request)
    {
        return Ok(await _stock.UpdateMovementAsync(id, request));
    }

    [HttpPost("movements/{id:long}/delete")]
    public async Task<ActionResult> DeleteMovement(long id)
    {
        await _stock.DeleteMovementAsync(id); return Ok();
    }

    [HttpGet("movements")]
    public async Task<ActionResult<List<MovementResponse>>> ListMovements(int? itemId, DateOnly? from, DateOnly? to, int take = 100)
        => await _stock.ListMovementsAsync(itemId, from, to, take);

    /// <summary>In, out and adjustments per item between two dates, with opening and closing balance.</summary>
    [HttpGet("report")]
    public async Task<ActionResult<List<StockReportRow>>> Report(DateOnly from, DateOnly to)
    {
        return await _stock.ReportAsync(from, to);
    }
}
