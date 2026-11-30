using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ExpensesController : ControllerBase
{
    private readonly ExpenseService _expenses;
    public ExpensesController(ExpenseService expenses) => _expenses = expenses;

    [HttpGet]
    public Task<ExpenseListResponse> List(DateOnly from, DateOnly to, bool includeCancelled = false)
        => _expenses.ListAsync(from, to, includeCancelled);

    [HttpGet("categories")]
    public Task<List<string>> Categories() => _expenses.CategoriesAsync();

    [HttpPost]
    public async Task<ActionResult<ExpenseRow>> Create(ExpenseRequest r) => Ok(await _expenses.CreateAsync(r));

    /// <summary>Correction: the old expense is cancelled (kept) and a new one replaces it.</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<ExpenseRow>> Update(int id, ExpenseRequest r) => Ok(await _expenses.UpdateAsync(id, r));

    [HttpPost("{id:int}/cancel")]
    public async Task<ActionResult<ExpenseRow>> Cancel(int id, CancelExpenseRequest? r) => Ok(await _expenses.CancelAsync(id, r));
}
