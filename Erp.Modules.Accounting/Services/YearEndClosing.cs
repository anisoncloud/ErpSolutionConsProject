using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Delivers accounting events to the handlers other modules registered.</summary>
    public interface IAccountingEventPublisher
    {
        /// <summary>Calls every registered handler. Handler failures are logged, never thrown: the accounting change has already committed.</summary>
        Task PublishAsync<TEvent>(TEvent accountingEvent) where TEvent : IAccountingEvent;
    }

    public class AccountingEventPublisher : IAccountingEventPublisher
    {
        private readonly IServiceProvider _services;
        private readonly ILogger<AccountingEventPublisher> _log;

        public AccountingEventPublisher(IServiceProvider services, ILogger<AccountingEventPublisher> log)
        {
            _services = services;
            _log = log;
        }

        public async Task PublishAsync<TEvent>(TEvent accountingEvent) where TEvent : IAccountingEvent
        {
            foreach (var handler in _services.GetServices<IAccountingEventHandler<TEvent>>())
            {
                try { await handler.HandleAsync(accountingEvent); }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Accounting event handler {Handler} failed for {Event}", handler.GetType().Name, typeof(TEvent).Name);
                }
            }
        }
    }

    /// <summary>The closing entry of a fiscal year: every income and expense balance is zeroed against retained earnings.</summary>
    public static class YearEndClosing
    {
        public record Balance(int AccountId, string Code, string Name, AccountType Type, decimal Net);

        public record Result(IReadOnlyList<VoucherLineInput> Lines, decimal TotalIncome, decimal TotalExpense)
        {
            public decimal NetProfit => TotalIncome - TotalExpense;
        }

        /// <summary>
        /// <paramref name="balances"/> are cumulative debit-minus-credit nets of income and expense accounts. Only those accounts and
        /// <paramref name="retainedEarningsId"/> are touched, so no balance-sheet account other than retained earnings can change.
        /// </summary>
        public static Result Build(IEnumerable<Balance> balances, int retainedEarningsId)
        {
            var open = balances.Where(b => b.Type is AccountType.Income or AccountType.Expense && b.Net != 0).ToList();
            if (open.Count == 0) throw new AccountingDomainException("There are no income or expense balances to close.");
            if (open.Any(b => b.AccountId == retainedEarningsId)) throw new AccountingDomainException("Retained earnings must be an equity account, not an income or expense account.");

            var lines = new List<VoucherLineInput>();
            foreach (var b in open.OrderBy(b => b.Code, StringComparer.Ordinal))
                lines.Add(b.Net > 0
                    ? new VoucherLineInput(b.AccountId, 0, b.Net, "Year-end closing")      // debit balance: credit it to zero
                    : new VoucherLineInput(b.AccountId, -b.Net, 0, "Year-end closing"));   // credit balance: debit it to zero

            var toRetained = lines.Sum(l => l.Debit) - lines.Sum(l => l.Credit);   // what is still needed to balance
            if (toRetained > 0) lines.Add(new VoucherLineInput(retainedEarningsId, 0, toRetained, "Profit for the year to retained earnings"));
            else if (toRetained < 0) lines.Add(new VoucherLineInput(retainedEarningsId, -toRetained, 0, "Loss for the year to retained earnings"));

            if (lines.Count < 2) throw new AccountingDomainException("Closing needs at least two lines; there is nothing to move to retained earnings.");
            var income = -open.Where(b => b.Type == AccountType.Income).Sum(b => b.Net);
            var expense = open.Where(b => b.Type == AccountType.Expense).Sum(b => b.Net);
            return new Result(lines, income, expense);
        }
    }
}
