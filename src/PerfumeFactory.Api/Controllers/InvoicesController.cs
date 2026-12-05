using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class InvoicesController : ControllerBase
{
    private readonly InvoiceService _invoices;
    private readonly InvoiceDeletionService _deletion;
    private readonly PaymentService _payments;
    private readonly PartyRankingService _ranking;
    private readonly ProfitService _profit;
    public InvoicesController(InvoiceService invoices, InvoiceDeletionService deletion, PaymentService payments, PartyRankingService ranking, ProfitService profit)
    { _invoices = invoices; _deletion = deletion; _payments = payments; _ranking = ranking; _profit = profit; }

    [HttpGet]
    public async Task<ActionResult<List<InvoiceResponse>>> List(InvoiceType? type, int? partyId, DateOnly? from, DateOnly? to, int take = 200)
        => await _invoices.ListAsync(type, partyId, from, to, take);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<InvoiceResponse>> Get(int id)
    {
        return await _invoices.GetAsync(id);
    }

    /// <summary>Posts an invoice and records its stock movements in one step (purchase = stock In, sale = stock Out).</summary>
    [HttpPost]
    public async Task<ActionResult<InvoiceResponse>> Create(CreateInvoiceRequest request)
    {
        return Ok(await _invoices.CreateAsync(request));
    }

    /// <summary>Edits a posted invoice (stock effect replaced in one transaction).</summary>
    [HttpPost("{id:int}/update")]
    public async Task<ActionResult<InvoiceResponse>> Update(int id, CreateInvoiceRequest request)
    {
        return Ok(await _invoices.UpdateAsync(id, request));
    }

    [HttpGet("{id:int}/delete-preview")]
    public async Task<ActionResult<InvoiceDeletePreview>> DeletePreview(int id)
    {
        return Ok(await _deletion.DeletePreviewAsync(id));
    }

    [HttpPost("{id:int}/delete")]
    public async Task<ActionResult<InvoiceDeletePreview>> Delete(int id)
    {
        return Ok(await _deletion.DeleteAsync(id));
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<ActionResult<InvoiceResponse>> Cancel(int id)
    {
        return Ok(await _invoices.CancelAsync(id));
    }

    [HttpPost("{id:int}/payments")]
    public async Task<ActionResult<InvoiceResponse>> AddPayment(int id, AddPaymentRequest request)
    {
        return Ok(await _payments.AddPaymentAsync(id, request));
    }

    [HttpPost("{id:int}/confirm-payments")]
    public async Task<ActionResult<InvoiceResponse>> ConfirmPayments(int id)
    {
        return Ok(await _payments.ConfirmPaymentsAsync(id));
    }

    /// <summary>Edits the amount, date or note of an active payment.</summary>
    [HttpPut("payments/{paymentId:int}")]
    public async Task<ActionResult<InvoiceResponse>> UpdatePayment(int paymentId, AddPaymentRequest request)
    {
        return Ok(await _payments.UpdatePaymentAsync(paymentId, request));
    }

    /// <summary>Cancels a payment record (a correction). Does not mean money was returned.</summary>
    [HttpPost("payments/{paymentId:int}/cancel")]
    public async Task<ActionResult<InvoiceResponse>> CancelPayment(int paymentId, CancelPaymentRequest? request)
    {
        return Ok(await _payments.CancelPaymentAsync(paymentId, request?.Reason));
    }

    /// <summary>Top suppliers (type=Purchase) or customers (type=Sale) in a period, by=value (AED) or by=count (invoices).</summary>
    [HttpGet("ranking")]
    public async Task<ActionResult<PartyRankingResponse>> Ranking(InvoiceType type, DateOnly from, DateOnly to, string by = "value", int take = 20, string? currency = null)
    {
        return await _ranking.RankingAsync(type, from, to, by, take, currency);
    }

    /// <summary>Profit between two dates (FIFO). Sales with unknown cost are reported separately, never as profit.
    /// The rates travel in the body: as a query string the map of every currency made the link longer than the server accepts,
    /// so the server refused the whole request before it reached the app.</summary>
    [HttpPost("profit")]
    public async Task<ActionResult<ProfitResponse>> Profit(ProfitRequest request)
    {   // rates: how many units of the reporting currency one unit of each code is worth
        var map = new Dictionary<string, decimal>();
        foreach (var kv in request.Rates ?? new Dictionary<string, decimal>())
        {
            if (kv.Value <= 0 || kv.Value > 1000000)
                throw new BusinessRuleException("Rates must look like USD:3.67 and be more than 0.");
            map[Currencies.Normalize(kv.Key)] = kv.Value;
        }
        return await _profit.GetAsync(request.From, request.To, request.Currency, map);
    }
}
