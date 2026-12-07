using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>The customer directory: prospects and customers with their contacts, from CRM or entered here.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.CustomerView)]
    public class CustomerController : Controller
    {
        private const int BlankContacts = 2;
        private readonly ICustomerDirectoryService _directory;
        public CustomerController(ICustomerDirectoryService directory) => _directory = directory;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, CustomerStage? stage, bool inactive = false)
        {
            ViewBag.Term = term;
            ViewBag.Stage = stage;
            ViewBag.Inactive = inactive;
            ViewBag.AccountingAvailable = _directory.AccountingAvailable;
            ViewBag.CrmAvailable = _directory.CrmAvailable;
            return View(await _directory.ListAsync(term, stage, inactive));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _directory.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.CustomerManage)]
        public IActionResult Create()
        {
            var dto = new CustomerEditDto();
            Pad(dto);
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.CustomerManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _directory.GetForEditAsync(id);
            if (dto is null) return NotFound();
            Pad(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.CustomerManage)]
        public async Task<IActionResult> Save(CustomerEditDto dto)
        {
            try
            {
                var id = await _directory.SaveAsync(dto);
                TempData["Success"] = "Customer saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                ViewBag.SamePhone = await _directory.FindByPhoneAsync(dto.Phone, dto.Id == 0 ? null : dto.Id);
                Pad(dto);
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.CustomerManage)]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            try { await _directory.SetActiveAsync(id, active); TempData["Success"] = active ? "Customer activated." : "Customer deactivated."; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet, Authorize(Policy = SalesPermissions.CustomerManage)]
        public async Task<IActionResult> Crm(string? term)
        {
            ViewBag.Term = term;
            ViewBag.CrmAvailable = _directory.CrmAvailable;
            return View(await _directory.SearchCrmAsync(term));
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.CustomerManage)]
        public async Task<IActionResult> AddFromCrm(int crmCompanyId)
        {
            try
            {
                var id = await _directory.AddFromCrmAsync(crmCompanyId);
                TempData["Success"] = "Customer added from CRM.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Crm));
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.CustomerManage)]
        public async Task<IActionResult> Import()
        {
            try
            {
                var r = await _directory.ImportFromAccountingAsync();
                TempData["Success"] = $"Imported {r.Imported} customer(s) from Accounting and linked {r.Linked} prospect(s); {r.Skipped} already in the directory.";
                if (r.Messages.Count > 0) TempData["Error"] = string.Join(" ", r.Messages.Take(10));
            }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        private static void Pad(CustomerEditDto dto)
        {
            dto.Contacts.RemoveAll(c => string.IsNullOrWhiteSpace(c.Name));
            for (var i = 0; i < BlankContacts; i++) dto.Contacts.Add(new CustomerContactDto());
        }
    }
}
