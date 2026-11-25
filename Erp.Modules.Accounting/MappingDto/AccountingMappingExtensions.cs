using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;

namespace Erp.Modules.Accounting.MappingDto
{
    public static class AccountingMappingExtensions
    {
        public static AccountNodeDto ToNodeDto(this Account a) => new()
        {
            Id = a.Id, ParentId = a.ParentId, Code = a.Code, Name = a.Name, NameBn = a.NameBn, Level = a.Level,
            AccountType = a.AccountType, NormalBalance = a.NormalBalance, IsGroup = a.IsGroup, IsActive = a.IsActive,
            IsBankAccount = a.IsBankAccount, IsCashAccount = a.IsCashAccount, IsControlAccount = a.IsControlAccount,
            IsSystem = a.IsSystem, HasPostings = a.HasPostings, CurrencyCode = a.CurrencyCode, OpeningBalance = a.OpeningBalance
        };

        public static AccountSaveDto ToSaveDto(this Account a) => new()
        {
            Id = a.Id, ParentId = a.ParentId, Code = a.Code, Name = a.Name, NameBn = a.NameBn, IsGroup = a.IsGroup,
            CurrencyCode = a.CurrencyCode, IsBankAccount = a.IsBankAccount, IsCashAccount = a.IsCashAccount,
            IsControlAccount = a.IsControlAccount, TaxCodeId = a.TaxCodeId,
            OpeningBalance = a.OpeningBalance, OpeningBalanceDate = a.OpeningBalanceDate
        };

        public static FiscalPeriodDto ToDto(this FiscalPeriod p) => new()
        {
            Id = p.Id, PeriodNumber = p.PeriodNumber, Name = p.Name, StartDate = p.StartDate, EndDate = p.EndDate,
            Status = p.Status, StatusChangedBy = p.StatusChangedBy, StatusChangedAt = p.StatusChangedAt, StatusReason = p.StatusReason
        };

        public static FiscalYearDto ToDto(this FiscalYear y) => new()
        {
            Id = y.Id, Name = y.Name, StartDate = y.StartDate, EndDate = y.EndDate, IsClosed = y.IsClosed,
            Periods = y.Periods.OrderBy(p => p.PeriodNumber).Select(p => p.ToDto()).ToList()
        };
    }
}
