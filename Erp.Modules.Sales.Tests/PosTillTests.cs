using Erp.Infrastructure.Data;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using PiStock = Erp.Modules.PurchaseInventory.Services.SalesStockService;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>Slice 8: returns at the till, the credit limit on till credit sales, X/Z reports and posting a closed session to Accounting.</summary>
    public partial class PosTests
    {
        private const int WalkInParty = 900;
        private readonly FakeAccounting _accounting = new();

        private void Settings(Action<SalesSettings> change, bool inventory = false)
        {
            using var db = new AppDbContext(_options);
            change(db.Set<SalesSettings>().Single());
            if (inventory) db.Add(new Erp.Modules.PurchaseInventory.Entities.PostingSettings { InventoryAccount = "1300" });
            db.SaveChanges();
        }

        private void TillAccounts() => Settings(s =>
        {
            s.PosWalkInPartyId = WalkInParty;
            s.PosCashAccount = "1110";
            s.PosCardAccount = "1120";
            s.PosWalletAccount = "1130";
        }, inventory: true);

        private void CreditLimit(decimal limit)
        {
            using var db = new AppDbContext(_options);
            var c = db.Set<Customer>().Single(x => x.Id == _customer);
            c.SetDetails(c.Code, c.Name, null, null, null, null, null, limit, 30, null, "test");
            db.SaveChanges();
        }

        private SalesPostingService Posting()
        {
            var uow = new UnitOfWork(new AppDbContext(_options));
            return new SalesPostingService(uow, new TestUser("accountant"), _accounting, new PiStock(uow));
        }

        private PosReturnInput Return(int session, int sale, int line, decimal qty, PosPaymentMethod method = PosPaymentMethod.Cash, string reason = "Damaged") =>
            new()
            {
                ClientReturnId = Guid.NewGuid(), SessionId = session, PosSaleId = sale, RefundMethod = method, Reason = reason, ReturnedAt = DateTime.UtcNow,
                Lines = { new PosReturnLineInput { PosSaleLineId = line, Quantity = qty } }
            };

        private async Task<int> LineIdAsync(string receipt) => (await Pos().FindSaleForReturnAsync(receipt)).Lines.Single().PosSaleLineId;

        [Fact]
        public async Task Goods_come_back_at_their_cost_and_the_money_from_the_drawer()
        {
            await TerminalAsync();
            var session = await OpenAsync(500);
            var sold = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(3) }, (PosPaymentMethod.Cash, 345)));
            Assert.Equal((7m, 420m), (Stock().Quantity, Stock().Value));

            var found = await Pos().FindSaleForReturnAsync(sold.ReceiptNumber.ToLowerInvariant());
            Assert.Equal((sold.Id, false, 3m, 0m), (found.Id, found.OnCredit, found.Lines.Single().Quantity, found.Lines.Single().Returned));
            var line = found.Lines.Single().PosSaleLineId;

            await Refused(() => Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 1, reason: "x")), "reason");
            await Refused(() => Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 1, PosPaymentMethod.Credit)), "cash, card or mobile wallet");
            await Refused(() => Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 4)), "Only 3");

            var input = Return(session, sold.Id, line, 1);
            var r = await Pos().SubmitReturnAsync(Device, input);
            var again = await Pos().SubmitReturnAsync(Device, input);
            Assert.StartsWith("PSR-", r.Number);
            Assert.Equal((100m, 15m, 115m, 60m), (r.Net, r.Vat, r.Total, r.Lines.Single().Cost));
            Assert.Equal((false, true, r.Id), (r.AlreadyRecorded, again.AlreadyRecorded, again.Id));
            Assert.Equal((8m, 480m), (Stock().Quantity, Stock().Value));                         // back at 60, once

            await Refused(() => Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 3)), "Only 2");
            Assert.Equal(1m, (await Pos().FindSaleForReturnAsync(sold.ReceiptNumber)).Lines.Single().Returned);
            Assert.Single((await Pos().GetSaleAsync(sold.Id))!.Returns!);
            await Refused(() => Pos(new TestUser("cashier", Security.SalesPermissions.PosReturn)).FindSaleForReturnAsync(sold.ReceiptNumber), "permission");

            // The drawer: 500 float + 345 taken - 115 refunded.
            var closed = await Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = session, Cash = 730 });
            Assert.Equal(730m, closed.Counts.Single(c => c.Method == PosPaymentMethod.Cash).Expected);
        }

        [Fact]
        public async Task A_return_of_a_sale_on_credit_lowers_what_the_customer_owes()
        {
            await TerminalAsync();
            var session = await OpenAsync();
            var credit = Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 30), (PosPaymentMethod.Credit, 200));
            credit.CustomerId = _customer;
            var sold = await Pos().SubmitSaleAsync(Device, credit);
            var line = await LineIdAsync(sold.ReceiptNumber);

            await Refused(() => Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 1)), "on credit");
            var r = await Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 1, PosPaymentMethod.Credit));
            Assert.Equal(115m, r.Total);
            Assert.Equal(85m, (await Pos().FindSaleForReturnAsync(sold.ReceiptNumber)).CreditLeft);
            await Refused(() => Pos().SubmitReturnAsync(Device, Return(session, sold.Id, line, 1, PosPaymentMethod.Credit)), "back office");
        }

        [Fact]
        public async Task A_till_sale_on_credit_follows_the_credit_limit()
        {
            await TerminalAsync();
            var session = await OpenAsync();
            CreditLimit(150);
            PosSaleInput OnCredit(decimal qty)
            {
                var s = Sale(session, new[] { Line(qty) }, (PosPaymentMethod.Credit, qty * 115));
                s.CustomerId = _customer;
                return s;
            }

            var first = await Pos().SubmitSaleAsync(Device, OnCredit(1));                        // 115 within 150
            Assert.False(first.NeedsReview);
            await Refused(() => Pos().SubmitSaleAsync(Device, OnCredit(1)), "credit limit is 150.00");   // 115 owed + 115

            Settings(s => s.CreditLimitAction = CreditLimitAction.Warn);
            var over = await Pos().SubmitSaleAsync(Device, OnCredit(1));
            Assert.True(over.NeedsReview);
            Assert.Contains("Sold over the limit", (await Pos().GetSaleAsync(over.Id))!.ReviewNote);
        }

        [Fact]
        public async Task The_x_report_shows_the_session_so_far_and_the_z_report_the_count()
        {
            await TerminalAsync();
            var session = await OpenAsync(500);
            var sold = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 300)));
            await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1) }, (PosPaymentMethod.Card, 115)));
            await Pos().SubmitReturnAsync(Device, Return(session, sold.Id, await LineIdAsync(sold.ReceiptNumber), 1));

            var x = (await Pos().ReportAsync(session))!;
            Assert.Equal((false, 2, 345m, 1, 115m, 230m), (x.IsFinal, x.Sales, x.SalesTotal, x.Returns, x.ReturnsTotal, x.NetTotal));
            Assert.Equal((15m, 200m, 30m), (x.VatByRate.Single().RatePercent, x.VatByRate.Single().Net, x.VatByRate.Single().Vat));
            var cash = x.Methods.Single(m => m.Method == PosPaymentMethod.Cash);
            Assert.Equal((230m, 115m, 615m, (decimal?)null), (cash.Takings, cash.Refunds, cash.Expected, cash.Counted));

            await Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = session, Cash = 610, Card = 115 });
            var z = (await Pos().ReportAsync(session))!;
            Assert.Equal((true, -5m), (z.IsFinal, z.Difference));
            Assert.Equal(((decimal?)610m, (decimal?)-5m), (z.Methods.Single(m => m.Method == PosPaymentMethod.Cash).Counted, z.Methods.Single(m => m.Method == PosPaymentMethod.Cash).Difference));
        }

        [Fact]
        public async Task Card_refunds_beyond_the_sessions_card_takings_are_left_for_accounting_by_hand()
        {
            TillAccounts();
            await TerminalAsync();
            var first = await OpenAsync(0);
            var sold = await Pos().SubmitSaleAsync(Device, Sale(first, new[] { Line(1) }, (PosPaymentMethod.Card, 115)));
            await Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = first, Card = 115 });

            var second = await OpenAsync(0);                                                    // refunded to card the next day
            await Pos().SubmitReturnAsync(Device, Return(second, sold.Id, await LineIdAsync(sold.ReceiptNumber), 1, PosPaymentMethod.Card));
            await Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = second });

            var row = Assert.Single(await Posting().ListAsync(false), r => r.Key == $"POSR:{second}:Card");
            Assert.Equal(-115m, row.Amount);
            await Refused(() => Posting().SendAsync(row.Key), "enter the refund in Accounting by hand");
            await Posting().SendAsync($"POSCN:{second}");                                       // the credit note still goes
            Assert.Equal(WalkInParty, Assert.Single(_accounting.CreditNotes).CustomerPartyId);
        }

        [Fact]
        public async Task A_closed_session_goes_to_accounting_as_one_sales_voucher_with_receipts_refunds_cost_and_over_short()
        {
            TillAccounts();
            await TerminalAsync();
            var session = await OpenAsync(500);
            var sold = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 300)));     // 230 cash
            await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1) }, (PosPaymentMethod.Card, 115)));
            var credit = Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 30), (PosPaymentMethod.Credit, 200));
            credit.CustomerId = _customer;
            var onCredit = await Pos().SubmitSaleAsync(Device, credit);
            await Pos().SubmitReturnAsync(Device, Return(session, sold.Id, await LineIdAsync(sold.ReceiptNumber), 1));
            await Pos().SubmitReturnAsync(Device, Return(session, onCredit.Id, await LineIdAsync(onCredit.ReceiptNumber), 1, PosPaymentMethod.Credit));

            Assert.DoesNotContain(await Posting().ListAsync(false), r => r.Key.StartsWith("POS"));       // open sessions wait
            await Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = session, Cash = 640, Card = 115 });   // expected 645

            var rows = (await Posting().ListAsync(false)).Where(r => r.Key.StartsWith("POS")).ToDictionary(r => r.Key);
            Assert.Equal(new[]
            {
                $"POSCN:{session}", $"POSCOGS:{session}", $"POSI:{onCredit.Id}", $"POSIC:", $"POSICM:", $"POSIM:{onCredit.Id}:Cash", $"POSIR:{onCredit.Id}:Cash",
                $"POSM:{session}:Card", $"POSM:{session}:Cash", $"POSMC:{session}", $"POSOS:{session}", $"POSR:{session}:Card", $"POSR:{session}:Cash", $"POSS:{session}"
            }.OrderBy(k => k), rows.Keys.Select(k => k.StartsWith("POSIC") ? k[..(k.IndexOf(':') + 1)] : k).OrderBy(k => k));

            await Posting().SendAllAsync();
            var invoice = _accounting.Invoices.Single(i => i.SourceKey == $"POSS:{session}");
            Assert.Equal((WalkInParty, 300m, 45m), (invoice.CustomerPartyId, invoice.Lines.Single(l => l.AccountCode == "4100").NetAmount, invoice.Vat.Single().Amount));
            var cn = _accounting.CreditNotes.Single(c => c.SourceKey == $"POSCN:{session}");
            Assert.Equal((WalkInParty, 100m, 15m), (cn.CustomerPartyId, cn.Lines.Single().NetAmount, cn.Vat.Single().Amount));
            var receipts = _accounting.Receipts.Where(r => r.SourceKey.StartsWith($"POSR:{session}:")).ToDictionary(r => r.CashAccountCode, r => r.Amount);
            Assert.Equal(new Dictionary<string, decimal> { ["1110"] = 115m, ["1120"] = 115m }, receipts);     // 230 cash taken - 115 refunded; card 115

            var cogs = _accounting.Sent.Single(v => v.SourceKey == $"POSCOGS:{session}");
            Assert.Equal(180m, cogs.Lines.Single(l => l.AccountCode == "5100").Debit);                  // 5 sold at 60, 2 back
            var overShort = _accounting.Sent.Single(v => v.SourceKey == $"POSOS:{session}");
            Assert.Equal((5m, 5m), (overShort.Lines.Single(l => l.AccountCode == "6900").Debit, overShort.Lines.Single(l => l.AccountCode == "1110").Credit));

            var creditInvoice = _accounting.Invoices.Single(i => i.SourceKey == $"POSI:{onCredit.Id}");
            Assert.Equal((100 + _customer, DateTime.Today.AddDays(0)), (creditInvoice.CustomerPartyId, creditInvoice.DueDate));
            Assert.Equal(30m, _accounting.Receipts.Single(r => r.SourceKey == $"POSIR:{onCredit.Id}:Cash").Amount);
            Assert.Equal((100 + _customer, 115m), (_accounting.CreditNotes.Single(c => c.SourceKey.StartsWith("POSIC:")).CustomerPartyId,
                _accounting.CreditNotes.Single(c => c.SourceKey.StartsWith("POSIC:")).Lines.Sum(l => l.NetAmount) + 15m));

            // Matches go once Accounting has posted both sides.
            Assert.Empty(_accounting.Matches);
            foreach (var k in new[] { $"POSS:{session}", $"POSCN:{session}", $"POSR:{session}:Cash", $"POSR:{session}:Card", $"POSI:{onCredit.Id}", $"POSIR:{onCredit.Id}:Cash" })
                _accounting.PostVoucher(k);
            _accounting.PostVoucher(_accounting.CreditNotes.Single(c => c.SourceKey.StartsWith("POSIC:")).SourceKey);
            await Posting().SendAllAsync();
            Assert.Equal(new[] { 30m, 115m, 115m, 115m, 115m }, _accounting.Matches.Select(m => m.Amount).OrderBy(a => a));
        }
    }
}
