using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ItemsController : ControllerBase
{
    private readonly ItemService _items;

    public ItemsController(ItemService items) => _items = items;

    /// <summary>List items with their current balance. lowOnly=true shows only items below the alert level of 5.</summary>
    [HttpGet]
    public async Task<ActionResult<List<ItemResponse>>> List(bool includeInactive = false, ItemKind? kind = null, bool lowOnly = false)
        => await _items.ListAsync(includeInactive, kind, lowOnly);

    /// <summary>Unit names he has typed, for the quantity suggestions. Most used first; typing a new one stays allowed.</summary>
    [HttpGet("units")]
    public async Task<ActionResult<List<string>>> Units() => await _items.GetUnitsAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ItemResponse>> Get(int id)
    {
        return await _items.GetAsync(id);
    }

    [HttpPost]
    public async Task<ActionResult<ItemResponse>> Create(CreateItemRequest request)
    {
        var created = await _items.CreateAsync(request);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Change name, unit name, currency or active flag. Use IsActive=false instead of deleting.</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<ItemResponse>> Update(int id, UpdateItemRequest request)
    {
        return await _items.UpdateAsync(id, request);
    }

    [HttpGet("{id:int}/delete-preview")]
    public async Task<ActionResult<ItemDeletePreview>> DeletePreview(int id)
    {
        return await _items.DeletePreviewAsync(id);
    }

    [HttpPost("{id:int}/delete")]
    public async Task<ActionResult<ItemDeletePreview>> Delete(int id)
    {
        return await _items.DeleteAsync(id);
    }
}
