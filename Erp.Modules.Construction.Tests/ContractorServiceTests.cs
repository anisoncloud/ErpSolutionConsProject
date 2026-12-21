using Erp.Infrastructure.Data;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    public class ContractorServiceTests : ServiceTestBase
    {
        private static readonly DateTime Today = DateTime.Today;
        private readonly FakeAccounting _accounting = new();
        private readonly int _p1, _p2, _closed;

        public ContractorServiceTests()
        {
            using var db = Db();
            Project P(string code, ProjectStatus status) { var p = Project.Create(code, code + " site", null, null, null, null, 0, null, "t"); p.SetStatus(status, "t"); db.Add(p); return p; }
            var p1 = P("P1", ProjectStatus.Running);
            var p2 = P("P2", ProjectStatus.Running);
            var closed = P("P9", ProjectStatus.Completed);
            db.Add(new ConstructionSetting { ContractorCostAccount = "5-1-4", ContractorPayableAccount = "2-1-9" });
            db.SaveChanges();
            (_p1, _p2, _closed) = (p1.Id, p2.Id, closed.Id);
        }

        private ContractorService Service(TestUser? user = null, bool withAccounting = true) =>
            new(new UnitOfWork(Db()), user ?? As("site"), withAccounting ? _accounting : null);

        private Task<int> NewContractorAsync(string name = "Karim Mistri", string? trade = "Rod binding") =>
            Service().SaveContractorAsync(new ContractorDto { Name = name, Trade = trade, Phone = "01700000000" });

        private Task<int> NewWorkOrderAsync(int contractor, int? project = null, decimal agreed = 250000, string work = "Rod binding") =>
            Service().SaveWorkOrderAsync(new WorkOrderDto { ProjectId = project ?? _p1, ContractorId = contractor, Description = work, WorkArea = "3rd floor slab", AgreedAmount = agreed });

        private async Task<int> PostAsync(ContractorTransactionKind kind, int workOrder, decimal amount, string? reference = null)
        {
            var id = await Service().SaveTransactionAsync(new ContractorTransactionDto
            {
                Kind = kind, WorkOrderId = workOrder, TransactionDate = Today, Amount = amount, Reference = reference,
                PaymentAccountCode = kind == ContractorTransactionKind.Payment ? "CASH" : null
            });
            await Service().PostTransactionAsync(id);
            return id;
        }

        [Fact]
        public async Task Contractors_and_work_orders_are_numbered()
        {
            var c = await NewContractorAsync();
            Assert.Equal("CTR-00001", (await Service().GetContractorAsync(c))!.Code);
            Assert.Equal("CTR-00002", (await Service().GetContractorAsync(await NewContractorAsync("Rahim")))!.Code);
            var wo = await NewWorkOrderAsync(c);
            var details = (await Service().GetWorkOrderAsync(wo))!.WorkOrder;
            Assert.Equal($"WO-{Today.Year}-0001", details.Number);
            Assert.Equal(("P1 - P1 site", "Karim Mistri", WorkOrderStatus.Open), (details.ProjectLabel, details.ContractorName, details.Status));
        }

        [Fact]
        public async Task Bills_and_payments_make_the_balance_and_the_journals()
        {
            var c = await NewContractorAsync();
            var wo = await NewWorkOrderAsync(c);
            await PostAsync(ContractorTransactionKind.Payment, wo, 20000, "advance");   // advance before any bill
            var w = (await Service().GetWorkOrderAsync(wo))!.WorkOrder;
            Assert.Equal(-20000m, w.Balance);
            var bill = await PostAsync(ContractorTransactionKind.Bill, wo, 100000, "RB-1");
            await PostAsync(ContractorTransactionKind.Payment, wo, 50000);

            w = (await Service().GetWorkOrderAsync(wo))!.WorkOrder;
            Assert.Equal((100000m, 70000m, 30000m, 150000m), (w.Billed, w.Paid, w.Balance, w.LeftToBill!.Value));
            Assert.Equal($"CB-{Today.Year}-0001", (await Service().GetTransactionAsync(bill))!.Number);

            var billJournal = _accounting.Journals.Single(j => j.SourceKey == $"CTR:{bill}");
            Assert.Equal(("5-1-4", 100000m, "P1"), (billJournal.Lines[0].AccountCode, billJournal.Lines[0].Debit, billJournal.Lines[0].CostCenter));
            Assert.Equal(("2-1-9", 100000m, (string?)null), (billJournal.Lines[1].AccountCode, billJournal.Lines[1].Credit, billJournal.Lines[1].CostCenter));
            Assert.Equal("RB-1", billJournal.Reference);
            var payment = _accounting.Journals.Last();
            Assert.Equal(("2-1-9", 50000m), (payment.Lines[0].AccountCode, payment.Lines[0].Debit));
            Assert.Equal(("CASH", 50000m), (payment.Lines[1].AccountCode, payment.Lines[1].Credit));
            Assert.All(payment.Lines, l => Assert.Null(l.CostCenter));

            var statement = (await Service().GetStatementAsync(c))!;
            Assert.Equal(30000m, statement.Contractor.Balance);
            Assert.Equal(new[] { -20000m, 80000m, 30000m }, statement.Ledger.Select(l => l.Balance));
            Assert.Equal(30000m, Assert.Single(await Service().ListContractorsAsync()).Balance);
        }

        [Fact]
        public async Task Drafts_cancelled_and_reversed_entries_do_not_count()
        {
            var wo = await NewWorkOrderAsync(await NewContractorAsync());
            await Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Bill, WorkOrderId = wo, TransactionDate = Today, Amount = 5000 });
            var cancelled = await Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Bill, WorkOrderId = wo, TransactionDate = Today, Amount = 7000 });
            await Service().CancelTransactionAsync(cancelled, "Wrong amount");
            var reversed = await PostAsync(ContractorTransactionKind.Bill, wo, 9000);
            _accounting.SetStatus($"CTR:{reversed}", "Posted");
            await Refused(() => Service().ReverseTransactionAsync(reversed, "Entered twice"), "Reverse that voucher in Accounting first");
            _accounting.SetStatus($"CTR:{reversed}", "Reversed");
            await Service().ReverseTransactionAsync(reversed, "Entered twice");

            var w = (await Service().GetWorkOrderAsync(wo))!.WorkOrder;
            Assert.Equal(0m, w.Billed);
            Assert.Equal(3, (await Service().GetWorkOrderAsync(wo))!.Transactions.Count);
        }

        [Fact]
        public async Task Completed_work_takes_payments_but_no_bills()
        {
            var wo = await NewWorkOrderAsync(await NewContractorAsync());
            await PostAsync(ContractorTransactionKind.Bill, wo, 100000);
            await Service().SetWorkOrderStatusAsync(wo, WorkOrderStatus.Completed);
            await Refused(() => PostAsync(ContractorTransactionKind.Bill, wo, 1000), "completed");
            await PostAsync(ContractorTransactionKind.Payment, wo, 100000);   // the final payment
            Assert.Equal(0m, (await Service().GetWorkOrderAsync(wo))!.WorkOrder.Balance);
            Assert.DoesNotContain((await Service().TransactionOptionsAsync(ContractorTransactionKind.Bill)).WorkOrders, w => w.Id == wo);
            Assert.Contains((await Service().TransactionOptionsAsync(ContractorTransactionKind.Payment)).WorkOrders, w => w.Id == wo);
            await Refused(() => Service().SetWorkOrderStatusAsync(wo, WorkOrderStatus.Cancelled), "bills or payments");
            await Service().SetWorkOrderStatusAsync(wo, WorkOrderStatus.Open);
        }

        [Fact]
        public async Task Bad_input_is_refused()
        {
            var c = await NewContractorAsync();
            await Refused(() => NewWorkOrderAsync(c, _closed), "closed");
            await Refused(() => NewWorkOrderAsync(c, agreed: -1), "negative");
            await Refused(() => NewWorkOrderAsync(c, work: " "), "work");
            await Refused(() => Service().SaveContractorAsync(new ContractorDto { Name = "" }), "name");
            var inactive = await NewContractorAsync("Old mason");
            await Service().SaveContractorAsync(new ContractorDto { Id = inactive, Name = "Old mason", IsActive = false });
            await Refused(() => NewWorkOrderAsync(inactive), "not active");

            var wo = await NewWorkOrderAsync(c);
            await Refused(() => PostAsync(ContractorTransactionKind.Bill, wo, 0), "greater than zero");
            await Refused(() => Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Payment, WorkOrderId = wo, TransactionDate = Today, Amount = 10 }), "paid from");
            await Refused(() => Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Payment, WorkOrderId = wo, TransactionDate = Today, Amount = 10, PaymentAccountCode = "5-1-4" }), "cash or bank");
            await Refused(() => Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Bill, WorkOrderId = wo, TransactionDate = Today.AddDays(1), Amount = 10 }), "future");
            var other = await NewWorkOrderAsync(c, _p2);
            var draft = await Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Bill, WorkOrderId = wo, TransactionDate = Today, Amount = 10 });
            await Refused(() => Service().SaveTransactionAsync(new ContractorTransactionDto { Id = draft, Kind = ContractorTransactionKind.Bill, WorkOrderId = other, TransactionDate = Today, Amount = 10 }), "cannot be changed");
        }

        [Fact]
        public async Task Bill_and_pay_together_posts_both_as_project_cost_and_paid()
        {
            var c = await NewContractorAsync();
            var wo = await NewWorkOrderAsync(c, agreed: 0);
            var dto = new ContractorTransactionDto { Kind = ContractorTransactionKind.Payment, WorkOrderId = wo, TransactionDate = Today, Amount = 15000,
                PaymentAccountCode = "cash", Reference = "Slip 7", Notes = "Week 3" };
            var (billId, paymentId) = await Service().BillAndPayAsync(dto);
            await Service().BillAndPayAsync(new ContractorTransactionDto { WorkOrderId = wo, TransactionDate = Today, Amount = 5000, PaymentAccountCode = "CASH" });

            var bill = (await Service().GetTransactionAsync(billId))!;
            var payment = (await Service().GetTransactionAsync(paymentId))!;
            Assert.Equal((ContractorTransactionKind.Bill, ContractorTransactionStatus.Posted, 15000m, "Slip 7", (string?)null),
                (bill.Kind, bill.Status, bill.Amount, bill.Reference, bill.PaymentAccountCode));
            Assert.Equal((ContractorTransactionKind.Payment, ContractorTransactionStatus.Posted, 15000m, "CASH", "Week 3"),
                (payment.Kind, payment.Status, payment.Amount, payment.PaymentAccountCode, payment.Notes));
            Assert.Equal(($"CB-{Today.Year}-0001", $"CP-{Today.Year}-0001"), (bill.Number, payment.Number));

            var w = (await Service().GetWorkOrderAsync(wo))!.WorkOrder;
            Assert.Equal((20000m, 20000m, 0m), (w.Billed, w.Paid, w.Balance));
            var cost = _accounting.Journals.Single(j => j.SourceKey == $"CTR:{billId}");
            Assert.Equal(("5-1-4", 15000m, "P1"), (cost.Lines[0].AccountCode, cost.Lines[0].Debit, cost.Lines[0].CostCenter));
            var paid = _accounting.Journals.Single(j => j.SourceKey == $"CTR:{paymentId}");
            Assert.Equal(("CASH", 15000m), (paid.Lines[1].AccountCode, paid.Lines[1].Credit));
            Assert.Equal(4, _accounting.Journals.Count);
        }

        [Fact]
        public async Task Bill_and_pay_together_needs_open_work_the_account_and_both_permissions()
        {
            var wo = await NewWorkOrderAsync(await NewContractorAsync());
            ContractorTransactionDto Dto(string? from = "CASH", decimal amount = 1000) =>
                new() { Kind = ContractorTransactionKind.Payment, WorkOrderId = wo, TransactionDate = Today, Amount = amount, PaymentAccountCode = from };
            await Refused(() => Service().BillAndPayAsync(Dto(from: null)), "paid from");
            await Refused(() => Service().BillAndPayAsync(Dto(from: "5-1-4")), "cash or bank");
            await Refused(() => Service().BillAndPayAsync(Dto(amount: 0)), "amount");
            await Refused(() => Service(As("clerk", ConstructionPermissions.ContractorManage)).BillAndPayAsync(Dto()), "permission");
            await Refused(() => Service(As("clerk", ConstructionPermissions.ContractorPost)).BillAndPayAsync(Dto()), "permission");
            await Service().SetWorkOrderStatusAsync(wo, WorkOrderStatus.Completed);
            await Refused(() => Service().BillAndPayAsync(Dto()), "completed");
            Assert.Empty((await Service().GetWorkOrderAsync(wo))!.Transactions);
            Assert.Empty(_accounting.Journals);
        }

        [Fact]
        public async Task Bills_over_the_agreed_amount_are_flagged()
        {
            var wo = await NewWorkOrderAsync(await NewContractorAsync(), agreed: 50000);
            await PostAsync(ContractorTransactionKind.Bill, wo, 60000);
            var w = (await Service().GetWorkOrderAsync(wo))!.WorkOrder;
            Assert.True(w.OverAgreed);
            Assert.Equal(-10000m, w.LeftToBill);
            var noAgreement = await NewWorkOrderAsync(await NewContractorAsync("Daily sardar"), agreed: 0);
            Assert.Null((await Service().GetWorkOrderAsync(noAgreement))!.WorkOrder.LeftToBill);
        }

        [Fact]
        public async Task Posting_needs_the_accounts_and_the_permission()
        {
            var wo = await NewWorkOrderAsync(await NewContractorAsync());
            var draft = await Service().SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Bill, WorkOrderId = wo, TransactionDate = Today, Amount = 10 });
            await Refused(() => Service(As("clerk", ConstructionPermissions.ContractorPost)).PostTransactionAsync(draft), "permission");
            await Refused(() => Service(As("guard", ConstructionPermissions.ContractorManage)).SaveContractorAsync(new ContractorDto { Name = "X" }), "permission");

            await Service().SaveSettingsAsync(new ConstructionSettingsDto { ContractorPayableAccount = "2-1-9" });
            await Refused(() => Service().PostTransactionAsync(draft), "Construction settings");
            await Refused(() => Service().SaveSettingsAsync(new ConstructionSettingsDto { ContractorCostAccount = "CASH", ContractorPayableAccount = "2-1-9" }), "cannot take postings");
            await Refused(() => Service().SaveSettingsAsync(new ConstructionSettingsDto { ContractorCostAccount = "2-1-9", ContractorPayableAccount = "2-1-9" }), "different");
            await Service().SaveSettingsAsync(new ConstructionSettingsDto { ContractorCostAccount = "5-1-4", ContractorPayableAccount = "2-1-9" });
            await Service().PostTransactionAsync(draft);
            Assert.Single(_accounting.Journals);
        }

        [Fact]
        public async Task Without_Accounting_entries_post_and_are_sent_later()
        {
            var wo = await NewWorkOrderAsync(await NewContractorAsync());
            var id = await Service(withAccounting: false).SaveTransactionAsync(new ContractorTransactionDto { Kind = ContractorTransactionKind.Bill, WorkOrderId = wo, TransactionDate = Today, Amount = 10 });
            await Service(withAccounting: false).PostTransactionAsync(id);
            Assert.Empty(_accounting.Journals);
            await Service().SendTransactionAsync(id);
            Assert.Equal("Draft", (await Service().GetTransactionAsync(id))!.VoucherStatus);
        }

        [Fact]
        public async Task Lists_filter_by_project_contractor_and_kind()
        {
            var karim = await NewContractorAsync();
            var rahim = await NewContractorAsync("Rahim", "Electric");
            var a = await NewWorkOrderAsync(karim);
            var b = await NewWorkOrderAsync(rahim, _p2, work: "Wiring");
            await PostAsync(ContractorTransactionKind.Bill, a, 100);
            await PostAsync(ContractorTransactionKind.Payment, b, 40);

            Assert.Single(await Service().ListWorkOrdersAsync(projectId: _p2));
            Assert.Single(await Service().ListWorkOrdersAsync(term: "Wiring"));
            Assert.Equal(2, (await Service().ListTransactionsAsync()).Count);
            Assert.Equal(40m, Assert.Single(await Service().ListTransactionsAsync(kind: ContractorTransactionKind.Payment)).Amount);
            Assert.Equal("Karim Mistri", Assert.Single(await Service().ListTransactionsAsync(contractorId: karim)).ContractorName);
            Assert.Single(await Service().ListContractorsAsync("Electric"));
        }
    }
}
