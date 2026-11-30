using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HealthController : ControllerBase
{
    private readonly AppDbContext _db;

    public HealthController(AppDbContext db) => _db = db;

    /// <summary>Checks that the API can reach PerfumeFactoryDb and read from it.</summary>
    [HttpGet("db")]
    public async Task<IActionResult> CheckDb()
    {
        try
        {
            if (!await _db.Database.CanConnectAsync())
                return StatusCode(503, new { connected = false, error = "Cannot connect to the database." });

            var categories = await _db.ExpenseCategories.CountAsync();
            var items = await _db.Items.CountAsync();
            return Ok(new { connected = true, expenseCategories = categories, items });
        }
        catch (Exception ex)
        {
            return StatusCode(503, new { connected = false, error = ex.Message });
        }
    }
}
