using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// How other modules put entries into accounting. They propose a draft; people (or a later automation with its own permissions)
    /// still submit, approve and post it, so the approval and zero-difference rules apply to system-generated vouchers too.
    /// </summary>
    public class AccountingIntegrationService : IAccountingIntegrationService
    {
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;

        public AccountingIntegrationService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
        }

        public async Task<SystemVoucherResult?> FindAsync(string sourceModule, string sourceKey)
        {
            var v = await _uow.Vouchers.FindBySourceAsync(_user.CompanyId, (sourceModule ?? string.Empty).Trim(), (sourceKey ?? string.Empty).Trim());
            return v is null ? null : ToResult(v, existed: true);
        }

        public async Task<SystemVoucherResult> CreateDraftVoucherAsync(SystemVoucherRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            _user.Require(AccountingPermissions.VoucherCreate);
            var module = (request.SourceModule ?? string.Empty).Trim();
            var key = (request.SourceKey ?? string.Empty).Trim();

            var existing = await FindAsync(module, key);
            if (existing != null) return existing;

            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
            var lines = new List<VoucherLineInput>();
            var n = 0;
            foreach (var l in request.Lines ?? Array.Empty<SystemVoucherLine>())
            {
                n++;
                if (!accounts.TryGetValue((l.AccountCode ?? string.Empty).Trim(), out var account))
                    throw new AccountingDomainException($"Line {n}: no account with code '{l.AccountCode}'.");
                if (!account.CanReceivePostings || account.IsControlAccount)
                    throw new AccountingDomainException($"Line {n}: '{account.Code} {account.Name}' cannot be posted to by another module (group, inactive or control account).");
                lines.Add(new VoucherLineInput(account.Id, l.Debit, l.Credit, l.Narration, l.CostCenter));
            }

            var voucher = Voucher.Create(_user.CompanyId, VoucherType.Journal, request.Date, request.Reference, request.Narration, "BDT", 1m, lines, _user.UserName);
            voucher.SetSource(module, key);
            await _uow.Vouchers.AddAsync(voucher);
            try
            {
                await _uow.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // a concurrent call with the same key won the unique index: return its voucher instead of failing
                var winner = await FindAsync(module, key);
                if (winner != null) return winner;
                throw;
            }
            await _audit.LogAsync("Create", "Voucher", voucher.Id, after: new { voucher.VoucherType, voucher.VoucherDate, SourceModule = module, SourceKey = key, Lines = lines.Count });
            await _uow.SaveChangesAsync();
            return ToResult(voucher, existed: false);
        }

        private static SystemVoucherResult ToResult(Voucher v, bool existed) => new(v.Id, existed, v.Status.ToString(), v.VoucherNo);
    }
}
