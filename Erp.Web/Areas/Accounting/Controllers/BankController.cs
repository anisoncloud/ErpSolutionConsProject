using System.Text;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.BankView)]
    public class BankController : Controller
    {
        private const long MaxUploadBytes = 5 * 1024 * 1024;
        private readonly IBankService _bank;

        public BankController(IBankService bank) => _bank = bank;

        // ---------- accounts ----------

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _bank.ListAccountsAsync());

        [HttpGet, Authorize(Policy = AccountingPermissions.BankManage)]
        public async Task<IActionResult> Create()
        {
            ViewBag.Ledgers = await _bank.GetBankLedgersAsync();
            return View("AccountForm", new BankAccountDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public async Task<IActionResult> Create(BankAccountDto dto)
        {
            dto.Id = 0;
            return await SaveAccountAsync(dto);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.BankManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _bank.GetAccountAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Ledgers = await _bank.GetBankLedgersAsync(dto.AccountId);
            return View("AccountForm", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public Task<IActionResult> Edit(BankAccountDto dto) => SaveAccountAsync(dto);

        // ---------- statements ----------

        [HttpGet]
        public async Task<IActionResult> Statements(int id)
        {
            var bank = await _bank.GetAccountAsync(id);
            if (bank is null) return NotFound();
            ViewBag.Bank = bank;
            return View(await _bank.ListStatementsAsync(id));
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage), RequestSizeLimit(MaxUploadBytes)]
        public async Task<IActionResult> Import(int id, IFormFile? file, decimal? openingBalance, decimal? closingBalance)
        {
            if (file is null || file.Length == 0) { TempData["Error"] = "Choose a statement file."; return RedirectToAction(nameof(Statements), new { id }); }
            if (file.Length > MaxUploadBytes) { TempData["Error"] = "The file is larger than 5 MB."; return RedirectToAction(nameof(Statements), new { id }); }
            try
            {
                using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var statementId = await _bank.ImportStatementAsync(new ImportStatementDto
                {
                    BankAccountId = id, FileName = Path.GetFileName(file.FileName), Content = await reader.ReadToEndAsync(),
                    OpeningBalance = openingBalance, ClosingBalance = closingBalance
                });
                var matched = await _bank.AutoMatchAsync(id);
                TempData["Success"] = $"Statement imported; {matched} line(s) matched automatically.";
                return RedirectToAction(nameof(Workbench), new { id = statementId });
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Statements), new { id });
            }
        }

        // ---------- matching ----------

        [HttpGet]
        public async Task<IActionResult> Workbench(int id)
        {
            var model = await _bank.GetWorkbenchAsync(id);
            if (model is null) return NotFound();
            ViewBag.AdjustmentAccounts = await _bank.GetAdjustmentAccountsAsync();
            return View(model);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public Task<IActionResult> AutoMatch(int id, int bankAccountId, int windowDays = 5) =>
            RunAsync(id, async () => TempData["Success"] = $"{await _bank.AutoMatchAsync(bankAccountId, windowDays)} match(es) made.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public Task<IActionResult> Match(int id, int bankAccountId, int[]? lineIds, int[]? entryIds) =>
            RunAsync(id, async () =>
            {
                await _bank.MatchAsync(bankAccountId, lineIds ?? Array.Empty<int>(), entryIds ?? Array.Empty<int>());
                TempData["Success"] = "Matched.";
            });

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public Task<IActionResult> Unmatch(int id, Guid groupId) =>
            RunAsync(id, async () => { await _bank.UnmatchAsync(groupId); TempData["Success"] = "Match undone."; });

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public Task<IActionResult> Adjust(int id, int lineId, int counterAccountId, string? narration) =>
            RunAsync(id, async () =>
            {
                var voucherId = await _bank.CreateAdjustmentAsync(lineId, counterAccountId, narration);
                TempData["Success"] = $"Draft voucher #{voucherId} created. Approve and post it, then run auto-match.";
            });

        // ---------- reconciliation ----------

        [HttpGet]
        public async Task<IActionResult> Reconcile(int id)
        {
            var model = await _bank.GetReconciliationAsync(id);
            return model is null ? NotFound() : View(model);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankReconcile)]
        public async Task<IActionResult> Complete(int id)
        {
            try
            {
                await _bank.CompleteReconciliationAsync(id);
                TempData["Success"] = "Reconciliation completed and its matches locked.";
            }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Reconcile), new { id });
        }

        // ---------- cheques ----------

        [HttpGet]
        public async Task<IActionResult> Cheques(int? bankAccountId, ChequeStatus? status)
        {
            ViewBag.Banks = await _bank.ListAccountsAsync();
            ViewBag.BankAccountId = bankAccountId;
            ViewBag.Status = status;
            return View(await _bank.ListChequesAsync(bankAccountId, status));
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public async Task<IActionResult> AddCheque(ChequeDto dto)
        {
            try
            {
                await _bank.SaveChequeAsync(dto);
                TempData["Success"] = "Cheque registered.";
            }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Cheques), new { bankAccountId = dto.BankAccountId });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.BankManage)]
        public async Task<IActionResult> ChequeStatus(int id, ChequeStatus status, DateTime? date, string? note, int? bankAccountId)
        {
            try
            {
                await _bank.SetChequeStatusAsync(id, status, date ?? DateTime.Today, note);
                TempData["Success"] = $"Cheque marked {status.ToString().ToLower()}.";
                if (status == Erp.Modules.Accounting.Enums.ChequeStatus.Bounced)
                    TempData["Success"] += " Reverse or correct the related voucher if the books need to change.";
            }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Cheques), new { bankAccountId });
        }

        // ---------- helpers ----------

        private async Task<IActionResult> SaveAccountAsync(BankAccountDto dto)
        {
            try
            {
                await _bank.SaveAccountAsync(dto);
                TempData["Success"] = "Bank account saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (AccountingDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                ViewBag.Ledgers = await _bank.GetBankLedgersAsync(dto.AccountId == 0 ? null : dto.AccountId);
                return View("AccountForm", dto);
            }
        }

        private async Task<IActionResult> RunAsync(int statementId, Func<Task> action)
        {
            try { await action(); }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Workbench), new { id = statementId });
        }
    }
}
