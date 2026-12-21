using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Repositories;
using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    /// <summary>
    /// Contractors, work orders, and their bills and payments. Posting sends a draft journal to Accounting (source "Construction",
    /// key "CTR:{id}"): a bill Dr contractor charges (project code as cost center) / Cr contractor payable; a payment Dr contractor
    /// payable / Cr the cash or bank account. The accounts come from <see cref="ConstructionSetting"/>. What each contractor is
    /// owed is kept here, from the posted bills and payments.
    /// </summary>
    public interface IContractorService
    {
        Task<List<ContractorDto>> ListContractorsAsync(string? term = null, bool includeInactive = false);
        Task<ContractorDto?> GetContractorAsync(int id);
        Task<int> SaveContractorAsync(ContractorDto dto);
        Task<ContractorStatementDto?> GetStatementAsync(int contractorId);

        Task<List<WorkOrderDto>> ListWorkOrdersAsync(int? projectId = null, int? contractorId = null, WorkOrderStatus? status = null, string? term = null);
        Task<WorkOrderDetailsDto?> GetWorkOrderAsync(int id);
        Task<WorkOrderFormOptions> WorkOrderOptionsAsync(int? keepProjectId = null, int? keepContractorId = null);
        Task<int> SaveWorkOrderAsync(WorkOrderDto dto);
        Task SetWorkOrderStatusAsync(int id, WorkOrderStatus status);

        Task<List<ContractorTransactionDto>> ListTransactionsAsync(ContractorTransactionKind? kind = null, int? projectId = null, int? contractorId = null,
            ContractorTransactionStatus? status = null, DateTime? from = null, DateTime? to = null);
        Task<ContractorTransactionDto?> GetTransactionAsync(int id);
        Task<ContractorTransactionFormOptions> TransactionOptionsAsync(ContractorTransactionKind kind, int? keepWorkOrderId = null);
        Task<int> SaveTransactionAsync(ContractorTransactionDto dto);
        /// <summary>
        /// Pays for work done now: a bill and a payment of the same amount, date and reference on one open work order, both saved and
        /// posted together (all or nothing), so the payment is booked as project cost at once. Returns the two ids.
        /// </summary>
        Task<(int BillId, int PaymentId)> BillAndPayAsync(ContractorTransactionDto dto);
        Task PostTransactionAsync(int id);
        Task SendTransactionAsync(int id);
        Task CancelTransactionAsync(int id, string reason);
        Task ReverseTransactionAsync(int id, string reason);

        Task<ConstructionSettingsDto> GetSettingsAsync();
        Task SaveSettingsAsync(ConstructionSettingsDto dto);
    }

    public class ContractorService : IContractorService
    {
        public static string Key(int id) => $"CTR:{id}";

        private readonly IConstructionUnitOfWork _uow;
        private readonly IConstructionUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;

        public ContractorService(IConstructionUnitOfWork uow, IConstructionUserContext user, IPurchaseAccountingGateway? accounting = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new ConstructionDomainException("You do not have permission to do this.");
        }

        private Task<T> InTransactionAsync<T>(Func<Task<T>> operation) => ConstructionPosting.InTransactionAsync(_uow, operation);

        private async Task<Dictionary<int, Project>> ProjectsAsync() =>
            await _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted).ToDictionaryAsync(p => p.Id);

        /// <summary>Posted billed and paid amounts per work order.</summary>
        private async Task<Dictionary<int, (decimal Billed, decimal Paid)>> FiguresAsync(IReadOnlyCollection<int>? workOrderIds = null)
        {
            var q = _uow.ContractorTransactions.Query().AsNoTracking().Where(t => !t.IsDeleted && t.Status == ContractorTransactionStatus.Posted);
            if (workOrderIds is not null) q = q.Where(t => workOrderIds.Contains(t.WorkOrderId));
            var rows = await q.GroupBy(t => new { t.WorkOrderId, t.Kind }).Select(g => new { g.Key.WorkOrderId, g.Key.Kind, Amount = g.Sum(t => t.Amount) }).ToListAsync();
            return rows.GroupBy(r => r.WorkOrderId).ToDictionary(g => g.Key, g => (
                g.Where(r => r.Kind == ContractorTransactionKind.Bill).Sum(r => r.Amount),
                g.Where(r => r.Kind == ContractorTransactionKind.Payment).Sum(r => r.Amount)));
        }

        // ================================================================== contractors

        public async Task<List<ContractorDto>> ListContractorsAsync(string? term = null, bool includeInactive = false)
        {
            var q = _uow.Contractors.Query().AsNoTracking().Where(c => !c.IsDeleted);
            if (!includeInactive) q = q.Where(c => c.IsActive);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(c => c.Code.Contains(t) || c.Name.Contains(t) || (c.Trade != null && c.Trade.Contains(t)) || (c.Phone != null && c.Phone.Contains(t)));
            }
            var list = await q.OrderBy(c => c.Name).ToListAsync();
            var orders = await _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => !w.IsDeleted)
                .Select(w => new { w.Id, w.ContractorId, w.Status }).ToListAsync();
            var figures = await FiguresAsync();
            return list.Select(c =>
            {
                var mine = orders.Where(w => w.ContractorId == c.Id).ToList();
                var dto = ToDto(c);
                dto.OpenWorkOrders = mine.Count(w => w.Status == WorkOrderStatus.Open);
                dto.Billed = mine.Sum(w => figures.GetValueOrDefault(w.Id).Billed);
                dto.Paid = mine.Sum(w => figures.GetValueOrDefault(w.Id).Paid);
                return dto;
            }).ToList();
        }

        private static ContractorDto ToDto(Contractor c) => new()
        {
            Id = c.Id, Code = c.Code, Name = c.Name, Trade = c.Trade, Phone = c.Phone, NationalId = c.NationalId, Address = c.Address,
            Notes = c.Notes, IsActive = c.IsActive
        };

        public async Task<ContractorDto?> GetContractorAsync(int id)
        {
            var c = await _uow.Contractors.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return c is null ? null : ToDto(c);
        }

        public async Task<int> SaveContractorAsync(ContractorDto dto)
        {
            Require(ConstructionPermissions.ContractorManage);
            var by = _user.UserName;
            return await InTransactionAsync(async () =>
            {
                Contractor c;
                if (dto.Id == 0)
                {
                    c = Contractor.Create(await ConstructionPosting.NextMasterCodeAsync(_uow, "CTR", by), dto.Name, dto.Trade, dto.Phone, dto.NationalId,
                        dto.Address, dto.Notes, by);
                    if (!dto.IsActive) c.Update(dto.Name, dto.Trade, dto.Phone, dto.NationalId, dto.Address, dto.Notes, false, by);
                    await _uow.Contractors.AddAsync(c);
                }
                else
                {
                    c = await _uow.Contractors.Query().FirstOrDefaultAsync(x => x.Id == dto.Id && !x.IsDeleted)
                        ?? throw new ConstructionDomainException("The contractor was not found.");
                    c.Update(dto.Name, dto.Trade, dto.Phone, dto.NationalId, dto.Address, dto.Notes, dto.IsActive, by);
                }
                await _uow.SaveChangesAsync();
                return c.Id;
            });
        }

        public async Task<ContractorStatementDto?> GetStatementAsync(int contractorId)
        {
            var contractor = (await ListContractorsAsync(includeInactive: true)).FirstOrDefault(c => c.Id == contractorId);
            if (contractor is null) return null;
            var orders = await ListWorkOrdersAsync(contractorId: contractorId);
            var byId = orders.ToDictionary(w => w.Id);
            var projects = await ProjectsAsync();
            var ids = byId.Keys.ToList();
            var posted = await _uow.ContractorTransactions.Query().AsNoTracking()
                .Where(t => !t.IsDeleted && t.Status == ContractorTransactionStatus.Posted && ids.Contains(t.WorkOrderId))
                .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id).ToListAsync();
            var balance = 0m;
            var ledger = new List<ContractorLedgerLine>();
            foreach (var t in posted)
            {
                var bill = t.Kind == ContractorTransactionKind.Bill ? t.Amount : 0;
                var pay = t.Kind == ContractorTransactionKind.Payment ? t.Amount : 0;
                balance += bill - pay;
                var wo = byId[t.WorkOrderId];
                ledger.Add(new ContractorLedgerLine
                {
                    TransactionId = t.Id, Date = t.TransactionDate, Number = t.Number, Kind = t.Kind, WorkOrderNumber = wo.Number ?? "",
                    ProjectCode = projects.TryGetValue(wo.ProjectId, out var p) ? p.Code : "?", Reference = t.Reference, Bill = bill, Payment = pay, Balance = balance
                });
            }
            return new ContractorStatementDto { Contractor = contractor, WorkOrders = orders, Ledger = ledger };
        }

        // ================================================================== work orders

        public async Task<List<WorkOrderDto>> ListWorkOrdersAsync(int? projectId = null, int? contractorId = null, WorkOrderStatus? status = null, string? term = null)
        {
            var q = _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => !w.IsDeleted);
            if (projectId is int p) q = q.Where(w => w.ProjectId == p);
            if (contractorId is int c) q = q.Where(w => w.ContractorId == c);
            if (status is WorkOrderStatus s) q = q.Where(w => w.Status == s);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(w => w.Number.Contains(t) || w.Description.Contains(t) || (w.WorkArea != null && w.WorkArea.Contains(t)));
            }
            var rows = await q.OrderByDescending(w => w.StartDate).ThenByDescending(w => w.Id).Take(500).ToListAsync();
            return await DescribeAsync(rows);
        }

        private async Task<List<WorkOrderDto>> DescribeAsync(List<ContractorWorkOrder> rows)
        {
            var projects = await ProjectsAsync();
            var contractors = await _uow.Contractors.Query().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
            var figures = await FiguresAsync(rows.Select(w => w.Id).ToList());
            return rows.Select(w =>
            {
                var f = figures.GetValueOrDefault(w.Id);
                return new WorkOrderDto
                {
                    Id = w.Id, Number = w.Number, ProjectId = w.ProjectId, ContractorId = w.ContractorId, Description = w.Description, WorkArea = w.WorkArea,
                    AgreedAmount = w.AgreedAmount, StartDate = w.StartDate, EndDate = w.EndDate, Notes = w.Notes, Status = w.Status,
                    ProjectLabel = projects.TryGetValue(w.ProjectId, out var p) ? $"{p.Code} - {p.Name}" : $"Project #{w.ProjectId}",
                    ContractorName = contractors.GetValueOrDefault(w.ContractorId) ?? "?", Billed = f.Billed, Paid = f.Paid
                };
            }).ToList();
        }

        public async Task<WorkOrderDetailsDto?> GetWorkOrderAsync(int id)
        {
            var w = await _uow.ContractorWorkOrders.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (w is null) return null;
            return new WorkOrderDetailsDto
            {
                WorkOrder = (await DescribeAsync(new List<ContractorWorkOrder> { w }))[0],
                Transactions = await QueryTransactionsAsync(workOrderId: id)
            };
        }

        public async Task<WorkOrderFormOptions> WorkOrderOptionsAsync(int? keepProjectId = null, int? keepContractorId = null)
        {
            var projects = (await ProjectsAsync()).Values.Where(p => p.IsOpen || p.Id == keepProjectId).OrderBy(p => p.Code)
                .Select(p => new ProjectLookupDto(p.Id, p.Code, p.Name, p.WarehouseId, p.Status.ToString(), p.IsActive)).ToList();
            var contractors = (await ListContractorsAsync(includeInactive: true)).Where(c => c.IsActive || c.Id == keepContractorId).ToList();
            return new WorkOrderFormOptions { Projects = projects, Contractors = contractors };
        }

        public async Task<int> SaveWorkOrderAsync(WorkOrderDto dto)
        {
            Require(ConstructionPermissions.ContractorManage);
            var by = _user.UserName;
            if (dto.Id == 0)
            {
                var project = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(p => p.Id == dto.ProjectId && !p.IsDeleted)
                              ?? throw new ConstructionDomainException("Choose the project.");
                if (!project.IsOpen) throw new ConstructionDomainException($"Project {project.Code} is closed for new work orders.");
                var contractor = await _uow.Contractors.Query().AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.ContractorId && !c.IsDeleted)
                                 ?? throw new ConstructionDomainException("Choose the contractor.");
                if (!contractor.IsActive) throw new ConstructionDomainException($"{contractor.Name} is not active.");
            }
            return await InTransactionAsync(async () =>
            {
                ContractorWorkOrder wo;
                if (dto.Id == 0)
                {
                    wo = ContractorWorkOrder.Create(await ConstructionPosting.NextNumberAsync(_uow, "WO", DateTime.Today, by), dto.ProjectId, dto.ContractorId,
                        dto.Description, dto.WorkArea, dto.AgreedAmount, dto.StartDate, dto.EndDate, dto.Notes, by);
                    await _uow.ContractorWorkOrders.AddAsync(wo);
                }
                else
                {
                    wo = await LoadWorkOrderAsync(dto.Id);
                    wo.Update(dto.Description, dto.WorkArea, dto.AgreedAmount, dto.StartDate, dto.EndDate, dto.Notes, by);
                }
                await _uow.SaveChangesAsync();
                return wo.Id;
            });
        }

        private async Task<ContractorWorkOrder> LoadWorkOrderAsync(int id) =>
            await _uow.ContractorWorkOrders.Query().FirstOrDefaultAsync(w => w.Id == id && !w.IsDeleted)
            ?? throw new ConstructionDomainException("The work order was not found.");

        public async Task SetWorkOrderStatusAsync(int id, WorkOrderStatus status)
        {
            Require(ConstructionPermissions.ContractorManage);
            var wo = await LoadWorkOrderAsync(id);
            if (status == WorkOrderStatus.Cancelled
                && await _uow.ContractorTransactions.ExistsAsync(t => t.WorkOrderId == id && !t.IsDeleted
                    && (t.Status == ContractorTransactionStatus.Posted || t.Status == ContractorTransactionStatus.Draft)))
                throw new ConstructionDomainException("This work order has bills or payments. Cancel or reverse them first, or mark the work completed.");
            wo.SetStatus(status, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        // ================================================================== bills and payments

        public Task<List<ContractorTransactionDto>> ListTransactionsAsync(ContractorTransactionKind? kind = null, int? projectId = null, int? contractorId = null,
            ContractorTransactionStatus? status = null, DateTime? from = null, DateTime? to = null) =>
            QueryTransactionsAsync(kind, projectId, contractorId, status, from, to, null);

        private async Task<List<ContractorTransactionDto>> QueryTransactionsAsync(ContractorTransactionKind? kind = null, int? projectId = null, int? contractorId = null,
            ContractorTransactionStatus? status = null, DateTime? from = null, DateTime? to = null, int? workOrderId = null)
        {
            var orders = _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => !w.IsDeleted);
            if (projectId is int p) orders = orders.Where(w => w.ProjectId == p);
            if (contractorId is int c) orders = orders.Where(w => w.ContractorId == c);
            if (workOrderId is int wid) orders = orders.Where(w => w.Id == wid);
            var woIds = await orders.Select(w => w.Id).ToListAsync();

            var q = _uow.ContractorTransactions.Query().AsNoTracking().Where(t => !t.IsDeleted && woIds.Contains(t.WorkOrderId));
            if (kind is ContractorTransactionKind k) q = q.Where(t => t.Kind == k);
            if (status is ContractorTransactionStatus s) q = q.Where(t => t.Status == s);
            if (from is DateTime f) q = q.Where(t => t.TransactionDate >= f.Date);
            if (to is DateTime e) q = q.Where(t => t.TransactionDate <= e.Date);
            var rows = await q.OrderByDescending(t => t.TransactionDate).ThenByDescending(t => t.Id).Take(500).ToListAsync();
            var used = rows.Select(r => r.WorkOrderId).Distinct().ToList();
            var describe = await DescribeAsync(await _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => used.Contains(w.Id)).ToListAsync());
            var byId = describe.ToDictionary(w => w.Id);
            return rows.Select(t => ToDto(t, byId[t.WorkOrderId])).ToList();
        }

        private static ContractorTransactionDto ToDto(ContractorTransaction t, WorkOrderDto wo) => new()
        {
            Id = t.Id, Kind = t.Kind, Number = t.Number, WorkOrderId = t.WorkOrderId, TransactionDate = t.TransactionDate, Amount = t.Amount,
            PaymentAccountCode = t.PaymentAccountCode, Reference = t.Reference, Notes = t.Notes, Status = t.Status,
            WorkOrderNumber = wo.Number, WorkOrderDescription = wo.Description, ProjectId = wo.ProjectId, ProjectLabel = wo.ProjectLabel,
            ContractorId = wo.ContractorId, ContractorName = wo.ContractorName, CreatedBy = t.CreatedBy, PostedBy = t.PostedBy, PostedAt = t.PostedAt,
            CancelReason = t.CancelReason, ReversalReason = t.ReversalReason
        };

        public async Task<ContractorTransactionDto?> GetTransactionAsync(int id)
        {
            var t = await _uow.ContractorTransactions.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (t is null) return null;
            var wo = await _uow.ContractorWorkOrders.Query().AsNoTracking().FirstAsync(w => w.Id == t.WorkOrderId);
            var dto = ToDto(t, (await DescribeAsync(new List<ContractorWorkOrder> { wo }))[0]);
            dto.AccountingConnected = _accounting is not null;
            if (_accounting is not null)
            {
                if (t.PaymentAccountCode is not null)
                    dto.PaymentAccountName = (await _accounting.ListCashAccountsAsync())
                        .FirstOrDefault(a => string.Equals(a.Code, t.PaymentAccountCode, StringComparison.OrdinalIgnoreCase))?.Name;
                if (t.Status is ContractorTransactionStatus.Posted or ContractorTransactionStatus.Reversed
                    && await ConstructionPosting.FindVoucherAsync(_accounting, Key(t.Id)) is { } v)
                {
                    dto.VoucherId = v.VoucherId;
                    dto.VoucherNo = v.VoucherNo;
                    dto.VoucherStatus = v.Status;
                }
            }
            return dto;
        }

        public async Task<ContractorTransactionFormOptions> TransactionOptionsAsync(ContractorTransactionKind kind, int? keepWorkOrderId = null)
        {
            var all = await ListWorkOrdersAsync();
            return new ContractorTransactionFormOptions
            {
                WorkOrders = all.Where(w => w.Id == keepWorkOrderId || w.Status == WorkOrderStatus.Open
                                            || (kind == ContractorTransactionKind.Payment && w.Status == WorkOrderStatus.Completed))
                    .OrderBy(w => w.ContractorName).ThenBy(w => w.Number).ToList(),
                CashAccounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync()
            };
        }

        /// <summary>A bill needs an open work order on an open project; a payment also goes to completed work (the final payment).</summary>
        private async Task CheckWorkOrderAsync(ContractorTransactionKind kind, int workOrderId)
        {
            var wo = await _uow.ContractorWorkOrders.Query().AsNoTracking().FirstOrDefaultAsync(w => w.Id == workOrderId && !w.IsDeleted)
                     ?? throw new ConstructionDomainException("Choose the work order.");
            if (wo.Status == WorkOrderStatus.Cancelled) throw new ConstructionDomainException($"Work order {wo.Number} is cancelled.");
            if (kind == ContractorTransactionKind.Bill)
            {
                if (wo.Status != WorkOrderStatus.Open) throw new ConstructionDomainException($"Work order {wo.Number} is completed: no more bills. Reopen it first.");
                var project = await _uow.Projects.Query().AsNoTracking().FirstAsync(p => p.Id == wo.ProjectId);
                if (!project.IsOpen) throw new ConstructionDomainException($"Project {project.Code} is closed for new bills.");
            }
        }

        public async Task<int> SaveTransactionAsync(ContractorTransactionDto dto)
        {
            Require(ConstructionPermissions.ContractorManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            ContractorTransaction? saved = dto.Id == 0 ? null
                : await _uow.ContractorTransactions.Query().AsNoTracking().FirstOrDefaultAsync(t => t.Id == dto.Id && !t.IsDeleted)
                  ?? throw new ConstructionDomainException("The entry was not found.");
            var kind = saved?.Kind ?? dto.Kind;
            if (saved is not null && saved.WorkOrderId != dto.WorkOrderId)
                throw new ConstructionDomainException("The work order of a saved entry cannot be changed; cancel it and enter a new one.");
            await CheckWorkOrderAsync(kind, dto.WorkOrderId);

            var payFrom = kind == ContractorTransactionKind.Payment ? (dto.PaymentAccountCode ?? "").Trim() : null;
            if (_accounting is not null && !string.IsNullOrEmpty(payFrom))
                payFrom = (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, payFrom, StringComparison.OrdinalIgnoreCase))?.Code
                          ?? throw new ConstructionDomainException($"Account {payFrom} is not an active cash or bank account.");

            return await InTransactionAsync(async () =>
            {
                ContractorTransaction t;
                if (saved is null)
                {
                    var number = await ConstructionPosting.NextNumberAsync(_uow, kind == ContractorTransactionKind.Bill ? "CB" : "CP", today, by);
                    t = ContractorTransaction.Create(kind, number, dto.WorkOrderId, dto.TransactionDate, dto.Amount, payFrom, dto.Reference, dto.Notes, today, by);
                    await _uow.ContractorTransactions.AddAsync(t);
                }
                else
                {
                    t = await LoadTransactionAsync(dto.Id);
                    t.Update(dto.TransactionDate, dto.Amount, payFrom, dto.Reference, dto.Notes, today, by);
                }
                await _uow.SaveChangesAsync();
                return t.Id;
            });
        }

        public async Task<(int BillId, int PaymentId)> BillAndPayAsync(ContractorTransactionDto dto)
        {
            Require(ConstructionPermissions.ContractorManage);
            Require(ConstructionPermissions.ContractorPost);
            if (dto.Id != 0) throw new ConstructionDomainException("Bill and pay together is only for a new payment.");
            if (dto.Amount <= 0) throw new ConstructionDomainException("Enter the amount.");
            await CheckWorkOrderAsync(ContractorTransactionKind.Bill, dto.WorkOrderId);   // the stricter rule: open work order, open project

            var payFrom = (dto.PaymentAccountCode ?? "").Trim();
            if (_accounting is not null)
            {
                if (payFrom.Length == 0) throw new ConstructionDomainException("Choose the cash or bank account the money was paid from.");
                payFrom = (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, payFrom, StringComparison.OrdinalIgnoreCase))?.Code
                          ?? throw new ConstructionDomainException($"Account {payFrom} is not an active cash or bank account.");
                await RequireSettingsAsync(ContractorTransactionKind.Bill);   // before anything changes
            }

            var today = DateTime.Today;
            var by = _user.UserName;
            return await InTransactionAsync(async () =>
            {
                var bill = ContractorTransaction.Create(ContractorTransactionKind.Bill, await ConstructionPosting.NextNumberAsync(_uow, "CB", today, by),
                    dto.WorkOrderId, dto.TransactionDate, dto.Amount, null, dto.Reference, dto.Notes, today, by);
                await _uow.ContractorTransactions.AddAsync(bill);
                var payment = ContractorTransaction.Create(ContractorTransactionKind.Payment, await ConstructionPosting.NextNumberAsync(_uow, "CP", today, by),
                    dto.WorkOrderId, dto.TransactionDate, dto.Amount, payFrom.Length == 0 ? null : payFrom, dto.Reference, dto.Notes, today, by);
                await _uow.ContractorTransactions.AddAsync(payment);
                await _uow.SaveChangesAsync();

                var now = DateTime.UtcNow;
                bill.MarkPosted(by, now);
                payment.MarkPosted(by, now);
                await _uow.SaveChangesAsync();
                await SendAsync(bill);      // a refusal by Accounting undoes both
                await SendAsync(payment);
                return (bill.Id, payment.Id);
            });
        }

        private async Task<ContractorTransaction> LoadTransactionAsync(int id) =>
            await _uow.ContractorTransactions.Query().FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted)
            ?? throw new ConstructionDomainException("The entry was not found.");

        public async Task PostTransactionAsync(int id)
        {
            Require(ConstructionPermissions.ContractorPost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var t = await LoadTransactionAsync(id);
                await CheckWorkOrderAsync(t.Kind, t.WorkOrderId);
                if (_accounting is not null) await RequireSettingsAsync(t.Kind);   // before anything changes
                t.MarkPosted(by, DateTime.UtcNow);
                await _uow.SaveChangesAsync();
                await SendAsync(t);   // a refusal by Accounting undoes the posting
                return id;
            });
        }

        public async Task SendTransactionAsync(int id)
        {
            Require(ConstructionPermissions.ContractorPost);
            if (_accounting is null) throw new ConstructionDomainException("Accounting is not available.");
            var t = await LoadTransactionAsync(id);
            if (t.Status != ContractorTransactionStatus.Posted) throw new ConstructionDomainException("Only a posted entry is sent to Accounting.");
            await SendAsync(t);
        }

        /// <summary>Bill: Dr contractor charges (project code) / Cr contractor payable. Payment: Dr contractor payable / Cr cash or bank.</summary>
        public static SystemVoucherRequest BuildJournal(ContractorTransaction t, ContractorWorkOrder wo, string projectCode, string contractorName,
            string? costAccount, string payableAccount)
        {
            var about = ConstructionPosting.Narrate($"{contractorName} - {wo.Number} {wo.Description}");
            var lines = t.Kind == ContractorTransactionKind.Bill
                ? new List<SystemVoucherLine>
                {
                    new(costAccount!, t.Amount, 0, about, projectCode),
                    new(payableAccount, 0, t.Amount, about)
                }
                : new List<SystemVoucherLine>
                {
                    new(payableAccount, t.Amount, 0, about),
                    new(t.PaymentAccountCode!, 0, t.Amount, $"Paid to {contractorName}")
                };
            var what = t.Kind == ContractorTransactionKind.Bill ? "Contractor bill" : "Contractor payment";
            return new SystemVoucherRequest(ConstructionPosting.Module, Key(t.Id), t.TransactionDate, t.Reference ?? t.Number,
                ConstructionPosting.Narrate($"{what} {t.Number}, project {projectCode}: {about}" + (t.Notes is null ? "" : $" ({t.Notes})")), lines);
        }

        private async Task<ConstructionSetting> RequireSettingsAsync(ContractorTransactionKind kind)
        {
            var settings = await _uow.ConstructionSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            if (settings is null || string.IsNullOrWhiteSpace(settings.ContractorPayableAccount)
                || (kind == ContractorTransactionKind.Bill && string.IsNullOrWhiteSpace(settings.ContractorCostAccount)))
                throw new ConstructionDomainException("Set the contractor charges and contractor payable accounts in Construction settings first.");
            return settings;
        }

        private async Task SendAsync(ContractorTransaction t)
        {
            if (_accounting is null) return;
            var settings = await RequireSettingsAsync(t.Kind);
            var wo = await _uow.ContractorWorkOrders.Query().AsNoTracking().FirstAsync(w => w.Id == t.WorkOrderId);
            var project = await _uow.Projects.Query().AsNoTracking().FirstAsync(p => p.Id == wo.ProjectId);
            var contractor = await _uow.Contractors.Query().AsNoTracking().FirstAsync(c => c.Id == wo.ContractorId);
            await ConstructionPosting.SendAsync(_accounting,
                BuildJournal(t, wo, project.Code, contractor.Name, settings.ContractorCostAccount, settings.ContractorPayableAccount!));
        }

        public async Task CancelTransactionAsync(int id, string reason)
        {
            Require(ConstructionPermissions.ContractorManage);
            var t = await LoadTransactionAsync(id);
            t.Cancel(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        public async Task ReverseTransactionAsync(int id, string reason)
        {
            Require(ConstructionPermissions.ContractorPost);
            var t = await LoadTransactionAsync(id);
            await ConstructionPosting.RequireNoLiveVoucherAsync(_accounting, Key(id), t.Kind == ContractorTransactionKind.Bill ? "bill" : "payment");
            t.MarkReversed(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        // ================================================================== settings

        public async Task<ConstructionSettingsDto> GetSettingsAsync()
        {
            var s = await _uow.ConstructionSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            return new ConstructionSettingsDto
            {
                ContractorCostAccount = s?.ContractorCostAccount, ContractorPayableAccount = s?.ContractorPayableAccount,
                SalaryAccount = s?.SalaryAccount, StaffAdvanceAccount = s?.StaffAdvanceAccount,
                Accounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListPostingAccountsAsync()
            };
        }

        public async Task SaveSettingsAsync(ConstructionSettingsDto dto)
        {
            Require(ConstructionPermissions.SetupManage);
            var accounts = _accounting is null ? null : await _accounting.ListPostingAccountsAsync();
            string? Check(string? code, string what)
            {
                code = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
                if (code is null || accounts is null) return code;
                return accounts.FirstOrDefault(a => string.Equals(a.Code, code, StringComparison.OrdinalIgnoreCase))?.Code
                       ?? throw new ConstructionDomainException($"{what}: account {code} cannot take postings (choose an active account, not a group, cash, bank or control account).");
            }
            var cost = Check(dto.ContractorCostAccount, "Contractor charges");
            var payable = Check(dto.ContractorPayableAccount, "Contractor payable");
            if (cost is not null && string.Equals(cost, payable, StringComparison.OrdinalIgnoreCase))
                throw new ConstructionDomainException("Contractor charges and contractor payable must be different accounts.");
            var salary = Check(dto.SalaryAccount, "Site staff salary");
            var advance = Check(dto.StaffAdvanceAccount, "Staff advances");
            if (salary is not null && string.Equals(salary, advance, StringComparison.OrdinalIgnoreCase))
                throw new ConstructionDomainException("Site staff salary and staff advances must be different accounts.");

            var s = await _uow.ConstructionSettings.Query().FirstOrDefaultAsync();
            if (s is null)
            {
                s = new ConstructionSetting { CreatedBy = _user.UserName };
                await _uow.ConstructionSettings.AddAsync(s);
            }
            s.ContractorCostAccount = cost;
            s.ContractorPayableAccount = payable;
            s.SalaryAccount = salary;
            s.StaffAdvanceAccount = advance;
            s.UpdatedBy = _user.UserName;
            s.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
        }
    }
}
