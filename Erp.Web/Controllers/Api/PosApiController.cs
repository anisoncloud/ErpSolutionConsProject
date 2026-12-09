using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Erp.Web.Controllers.Api
{
    /// <summary>
    /// POS API, version 1 (JSON). The till signs in with the normal login cookie and names its device in the <c>X-Pos-Device</c> header;
    /// POST calls carry the anti-forgery token in the <c>RequestVerificationToken</c> header. A refusal is a 400 with <c>{ error }</c>.
    /// The same endpoints will serve offline sync later, so their shapes change only in a new version.
    /// </summary>
    [ApiController]
    [Route("api/pos/v1")]
    [Authorize(Policy = SalesPermissions.PosSell)]
    [PosErrors]
    public class PosApiController : ControllerBase
    {
        public const string DeviceHeader = "X-Pos-Device";
        private readonly IPosApiService _pos;

        public PosApiController(IPosApiService pos) => _pos = pos;

        private string Device => Request.Headers[DeviceHeader].ToString();

        [HttpGet("bootstrap")]
        public Task<PosBootstrapDto> Bootstrap() => _pos.BootstrapAsync(Device);

        [HttpPost("device/link"), ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.PosTerminalManage)]
        public Task<PosTerminalInfo> Link([FromBody] LinkRequest body) => _pos.LinkDeviceAsync(Device, body.TerminalId);

        [HttpGet("products")]
        public Task<PosPage<PosProductDto>> Products(DateTime? changedSince, int take = 500) => _pos.ProductsAsync(Utc(changedSince), take);

        [HttpGet("customers")]
        public Task<PosPage<PosCustomerDto>> Customers(DateTime? changedSince, int take = 500) => _pos.CustomersAsync(Utc(changedSince), take);

        [HttpGet("vatcodes")]
        public Task<IReadOnlyList<PosVatCodeDto>> VatCodes() => _pos.VatCodesAsync();

        [HttpPost("customers"), ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.PosCustomerCreate)]
        public Task<PosQuickAddResult> AddCustomer([FromBody] PosQuickAddDto dto) => _pos.QuickAddCustomerAsync(dto);

        [HttpPost("sessions/open"), ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.PosSessionManage)]
        public Task<PosSessionInfo> OpenSession([FromBody] PosOpenSessionDto dto) => _pos.OpenSessionAsync(Device, dto);

        [HttpPost("sessions/close"), ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.PosSessionManage)]
        public Task<PosSessionResultDto> CloseSession([FromBody] PosCloseSessionDto dto) => _pos.CloseSessionAsync(Device, dto);

        [HttpPost("sales"), ValidateAntiForgeryToken]
        public Task<PosSaleResultDto> Sale([FromBody] PosSaleInput sale) => _pos.SubmitSaleAsync(Device, sale);

        [HttpGet("sales/lookup"), Authorize(Policy = SalesPermissions.PosReturn)]
        public Task<PosReturnableSaleDto> FindSale(string receipt) => _pos.FindSaleForReturnAsync(receipt);

        [HttpPost("returns"), ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.PosReturn)]
        public Task<PosReturnResultDto> Return([FromBody] PosReturnInput input) => _pos.SubmitReturnAsync(Device, input);

        /// <summary>X report while the session is open, Z report once closed.</summary>
        [HttpGet("sessions/{id:int}/report")]
        public async Task<ActionResult<PosSessionReportDto>> Report(int id) => (await _pos.ReportAsync(id)) is { } r ? r : NotFound();

        /// <summary>Times from the device are UTC (ISO 8601 with Z); one without a zone is taken as UTC.</summary>
        private static DateTime? Utc(DateTime? t) => t is DateTime d ? (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;

        public record LinkRequest(int TerminalId);
    }

    /// <summary>Business refusals as 400 <c>{ error }</c>, so the till can show the message.</summary>
    public class PosErrorsAttribute : ExceptionFilterAttribute
    {
        public override void OnException(ExceptionContext context)
        {
            if (context.Exception is SalesDomainException ex)
            {
                context.Result = new BadRequestObjectResult(new { error = ex.Message });
                context.ExceptionHandled = true;
            }
        }
    }
}
