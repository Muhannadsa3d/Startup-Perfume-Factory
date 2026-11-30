using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PartiesController : ControllerBase
{
    private readonly PartyService _parties;
    public PartiesController(PartyService parties) => _parties = parties;

    /// <summary>Suppliers and customers. kind=Supplier or Customer also returns parties marked Both.</summary>
    [HttpGet]
    public async Task<ActionResult<List<PartyResponse>>> List(PartyType? kind = null, bool includeInactive = false)
        => await _parties.ListAsync(kind, includeInactive);

    [HttpPost]
    public async Task<ActionResult<PartyResponse>> Create(PartyRequest request)
    {
        return Ok(await _parties.CreateAsync(request));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<PartyResponse>> Update(int id, PartyRequest request)
    {
        return Ok(await _parties.UpdateAsync(id, request));
    }

    [HttpPost("{id:int}/delete")]
    public async Task<ActionResult<PartyDeleteResult>> Delete(int id)
    {
        return Ok(await _parties.DeleteAsync(id));
    }
}
