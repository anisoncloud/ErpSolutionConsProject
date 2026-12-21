using Erp.Core.Contracts.Construction;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Stock issues and stock adjustments.</summary>
    public interface IStockDocumentService
    {
        Task<List<IssueListItemDto>> ListIssuesAsync(StockIssueStatus? status, string? term, int? projectId = null);
        /// <summary>Open construction projects for the issue form (empty without Construction).</summary>
        Task<IReadOnlyList<ProjectLookupDto>> ListProjectsAsync();
        Task<IssueDetailsDto?> GetIssueAsync(int id);
        Task<IssueEditDto?> GetIssueForEditAsync(int id);
        Task<int> SaveIssueAsync(IssueEditDto dto);
        Task PostIssueAsync(int id);
        Task CancelIssueAsync(int id, string reason);
        Task ReverseIssueAsync(int id, string reason);

        Task<List<AdjustmentListItemDto>> ListAdjustmentsAsync(StockAdjustmentStatus? status, string? term);
        Task<AdjustmentDetailsDto?> GetAdjustmentAsync(int id);
        Task<AdjustmentEditDto?> GetAdjustmentForEditAsync(int id);
        Task<int> SaveAdjustmentAsync(AdjustmentEditDto dto);
        Task SubmitAdjustmentAsync(int id);
        /// <summary>Approves and posts in one step.</summary>
        Task ApproveAdjustmentAsync(int id);
        Task RejectAdjustmentAsync(int id, string reason);
        Task CancelAdjustmentAsync(int id, string reason);
    }

    public class StockDocumentService : IStockDocumentService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly IProjectLookup? _projects;

        public StockDocumentService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, IProjectLookup? projects = null)
        {
            _uow = uow;
            _user = user;
            _projects = projects;
        }

        public async Task<IReadOnlyList<ProjectLookupDto>> ListProjectsAsync() =>
            _projects is null ? Array.Empty<ProjectLookupDto>() : await _projects.ListAsync(openOnly: true);

        private async Task<Dictionary<int, string>> ProjectLabelsAsync() =>
            _projects is null ? new() : (await _projects.ListAsync(openOnly: false)).ToDictionary(p => p.Id, p => $"{p.Code} - {p.Name}");

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private Task<int> InTransactionAsync(Func<Task<int>> operation) => StockLedger.InTransactionAsync(_uow, operation);

        private async Task<Dictionary<int, Product>> ProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        }

        private async Task CheckWarehouseAsync(int warehouseId)
        {
            var warehouse = await _uow.Warehouses.GetByIdAsync(warehouseId);
            if (warehouse is null || warehouse.IsDeleted || !warehouse.IsActive) throw new PiDomainException("Choose an active warehouse.");
        }

        private async Task CheckProductsAsync(IReadOnlyCollection<int> ids)
        {
            var products = await ProductsAsync(ids);
            foreach (var id in ids)
            {
                var p = products.GetValueOrDefault(id);
                if (p is null || p.IsDeleted) throw new PiDomainException("A product on the document was not found.");
                if (!p.IsStocked) throw new PiDomainException($"{p.Code} is not a stocked product.");
            }
        }

        private async Task<List<StockDocumentLineDto>> DescribeLinesAsync(int warehouseId, List<StockDocumentLineDto> lines)
        {
            var ids = lines.Select(l => l.ProductId).ToList();
            var products = await ProductsAsync(ids);
            var onHand = await _uow.StockBalances.Query().AsNoTracking()
                .Where(b => b.WarehouseId == warehouseId && ids.Contains(b.ProductId))
                .ToDictionaryAsync(b => b.ProductId, b => b.Quantity);
            foreach (var l in lines)
            {
                var p = products.GetValueOrDefault(l.ProductId);
                l.ProductCode = p?.Code ?? "?";
                l.ProductName = p?.Name ?? "?";
                l.UnitCode = p?.UnitOfMeasure?.Code;
                l.OnHand = onHand.GetValueOrDefault(l.ProductId);
            }
            return lines;
        }

        private Task<Dictionary<int, string>> WarehouseNamesAsync() => _uow.Warehouses.Query().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);

        // ================================================================== issues

        private async Task<StockIssue> LoadIssueAsync(int id) =>
            await _uow.StockIssues.Query().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted)
            ?? throw new PiDomainException("The stock issue was not found.");

        public async Task<List<IssueListItemDto>> ListIssuesAsync(StockIssueStatus? status, string? term, int? projectId = null)
        {
            var q = _uow.StockIssues.Query().AsNoTracking().Where(i => !i.IsDeleted);
            if (status is StockIssueStatus s) q = q.Where(i => i.Status == s);
            if (projectId is int pid) q = q.Where(i => i.ProjectId == pid);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(i => i.Number.Contains(t) || i.IssuedTo.Contains(t) || (i.WorkArea != null && i.WorkArea.Contains(t)));
            }
            var rows = await q.OrderByDescending(i => i.Id).Take(500).ToListAsync();
            var names = await WarehouseNamesAsync();
            var projects = await ProjectLabelsAsync();
            return rows.Select(i => new IssueListItemDto
            {
                Id = i.Id, Number = i.Number, IssueDate = i.IssueDate, IssuedTo = i.IssuedTo, Status = i.Status,
                WarehouseName = names.GetValueOrDefault(i.WarehouseId) ?? "?", WorkArea = i.WorkArea,
                ProjectLabel = i.ProjectId is int p ? projects.GetValueOrDefault(p) ?? $"Project #{p}" : null
            }).ToList();
        }

        public async Task<IssueDetailsDto?> GetIssueAsync(int id)
        {
            var i = await _uow.StockIssues.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (i is null) return null;
            var names = await WarehouseNamesAsync();
            var projects = await ProjectLabelsAsync();
            return new IssueDetailsDto
            {
                ProjectId = i.ProjectId, WorkArea = i.WorkArea,
                ProjectLabel = i.ProjectId is int p ? projects.GetValueOrDefault(p) ?? $"Project #{p}" : null,
                Id = i.Id, Number = i.Number, WarehouseName = names.GetValueOrDefault(i.WarehouseId) ?? "?", IssueDate = i.IssueDate,
                IssuedTo = i.IssuedTo, Purpose = i.Purpose, Status = i.Status, CreatedBy = i.CreatedBy, PostedBy = i.PostedBy,
                PostedAt = i.PostedAt, CancelReason = i.CancelReason, ReversalReason = i.ReversalReason,
                Lines = await DescribeLinesAsync(i.WarehouseId, i.Lines.OrderBy(l => l.Id)
                    .Select(l => new StockDocumentLineDto { ProductId = l.ProductId, Quantity = l.Quantity, UnitCost = l.UnitCost, Value = l.Value }).ToList())
            };
        }

        public async Task<IssueEditDto?> GetIssueForEditAsync(int id)
        {
            var i = await _uow.StockIssues.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (i is null || i.Status != StockIssueStatus.Draft) return null;
            return new IssueEditDto
            {
                Id = i.Id, Number = i.Number, WarehouseId = i.WarehouseId, IssueDate = i.IssueDate, IssuedTo = i.IssuedTo, Purpose = i.Purpose,
                ProjectId = i.ProjectId, WorkArea = i.WorkArea,
                Lines = i.Lines.OrderBy(l => l.Id).Select(l => new IssueLineEditDto { ProductId = l.ProductId, Quantity = l.Quantity }).ToList()
            };
        }

        public async Task<int> SaveIssueAsync(IssueEditDto dto)
        {
            Require(PurchaseInventoryPermissions.IssueManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var lines = dto.Lines.Where(l => l.ProductId != 0).Select(l => new IssueLineInput(l.ProductId, l.Quantity)).ToList();
            var keeping = dto.ProjectId is int pid && dto.Id != 0 && await _uow.StockIssues.ExistsAsync(i => i.Id == dto.Id && i.ProjectId == pid);
            var (warehouseId, projectId, project) = await ProjectStores.ResolveAsync(_uow, _projects, dto.WarehouseId, dto.ProjectId, keeping, "issues");
            // On a site, the goods go to the project itself unless a person or team is named.
            var issuedTo = string.IsNullOrWhiteSpace(dto.IssuedTo) && project is not null ? $"Project {project.Code}" : dto.IssuedTo;
            await CheckProductsAsync(lines.Select(l => l.ProductId).ToList());

            return await InTransactionAsync(async () =>
            {
                StockIssue issue;
                if (dto.Id == 0)
                {
                    var number = await DocumentNumbers.NextAsync(_uow, "ISS", "ISS", today, by);
                    issue = StockIssue.Create(number, warehouseId, dto.IssueDate, issuedTo, dto.Purpose, today, by, projectId, dto.WorkArea);
                    await _uow.StockIssues.AddAsync(issue);
                }
                else
                {
                    issue = await LoadIssueAsync(dto.Id);
                    issue.SetHeader(warehouseId, dto.IssueDate, issuedTo, dto.Purpose, today, by, projectId, dto.WorkArea);
                }
                issue.SetLines(lines, by);
                await _uow.SaveChangesAsync();   // the new id exists only after the insert
                return issue.Id;
            });
        }

        public async Task PostIssueAsync(int id)
        {
            Require(PurchaseInventoryPermissions.IssuePost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var issue = await LoadIssueAsync(id);
                issue.MarkPosted(by, DateTime.UtcNow);
                var products = await ProductsAsync(issue.Lines.Select(l => l.ProductId));
                foreach (var line in issue.Lines.OrderBy(l => l.Id))
                {
                    var code = products[line.ProductId].Code;
                    await StockLedger.RequireNotBackdatedAsync(_uow, line.ProductId, issue.WarehouseId, issue.IssueDate, code);
                    var balance = await StockLedger.BalanceAsync(_uow, line.ProductId, issue.WarehouseId, by);
                    line.UnitCost = balance.AverageCost;
                    line.Value = balance.Issue(line.Quantity, code);
                    await StockLedger.RecordAsync(_uow, balance, StockMovementType.Issue, issue.IssueDate,
                        -line.Quantity, line.UnitCost, -line.Value, issue.Id, issue.Number, by);
                }
                return issue.Id;
            });
        }

        public async Task CancelIssueAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.IssueManage);
            await InTransactionAsync(async () =>
            {
                var issue = await LoadIssueAsync(id);
                issue.Cancel(reason, _user.UserName);
                return issue.Id;
            });
        }

        public async Task ReverseIssueAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.IssuePost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var issue = await LoadIssueAsync(id);
                issue.MarkReversed(reason, by);
                foreach (var line in issue.Lines.OrderBy(l => l.Id))
                {
                    var balance = await StockLedger.BalanceAsync(_uow, line.ProductId, issue.WarehouseId, by);
                    // Sales may have taken the stock below zero since; the returned goods settle that shortfall.
                    var correction = balance.ShortfallCorrection(line.Quantity, line.Value);
                    balance.PutBack(line.Quantity, line.Value);
                    await StockLedger.RecordAsync(_uow, balance, StockMovementType.IssueReversal, DateTime.Today,
                        line.Quantity, line.UnitCost, line.Value, issue.Id, issue.Number, by);
                    await StockLedger.CorrectShortfallAsync(_uow, balance, correction, DateTime.Today, issue.Id, issue.Number, by);
                }
                return issue.Id;
            });
        }

        // ============================================================= adjustments

        private async Task<StockAdjustment> LoadAdjustmentAsync(int id) =>
            await _uow.StockAdjustments.Query().Include(a => a.Lines).FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted)
            ?? throw new PiDomainException("The stock adjustment was not found.");

        public async Task<List<AdjustmentListItemDto>> ListAdjustmentsAsync(StockAdjustmentStatus? status, string? term)
        {
            var q = _uow.StockAdjustments.Query().AsNoTracking().Where(a => !a.IsDeleted);
            if (status is StockAdjustmentStatus s) q = q.Where(a => a.Status == s);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(a => a.Number.Contains(t) || a.Reason.Contains(t));
            }
            var rows = await q.OrderByDescending(a => a.Id).Take(500).ToListAsync();
            var names = await WarehouseNamesAsync();
            return rows.Select(a => new AdjustmentListItemDto
            {
                Id = a.Id, Number = a.Number, AdjustmentDate = a.AdjustmentDate, Reason = a.Reason, PreparedBy = a.CreatedBy, Status = a.Status,
                WarehouseName = names.GetValueOrDefault(a.WarehouseId) ?? "?"
            }).ToList();
        }

        public async Task<AdjustmentDetailsDto?> GetAdjustmentAsync(int id)
        {
            var a = await _uow.StockAdjustments.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (a is null) return null;
            var names = await WarehouseNamesAsync();
            return new AdjustmentDetailsDto
            {
                Id = a.Id, Number = a.Number, WarehouseName = names.GetValueOrDefault(a.WarehouseId) ?? "?", AdjustmentDate = a.AdjustmentDate,
                Reason = a.Reason, Status = a.Status, CreatedBy = a.CreatedBy, ApprovedBy = a.ApprovedBy, ApprovedAt = a.ApprovedAt,
                RejectionReason = a.RejectionReason, CancelReason = a.CancelReason,
                Lines = await DescribeLinesAsync(a.WarehouseId, a.Lines.OrderBy(l => l.Id)
                    .Select(l => new StockDocumentLineDto { ProductId = l.ProductId, Quantity = l.Quantity, UnitCost = l.UnitCost, Value = l.Value }).ToList())
            };
        }

        public async Task<AdjustmentEditDto?> GetAdjustmentForEditAsync(int id)
        {
            var a = await _uow.StockAdjustments.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (a is null || a.Status != StockAdjustmentStatus.Draft) return null;
            return new AdjustmentEditDto
            {
                Id = a.Id, Number = a.Number, WarehouseId = a.WarehouseId, AdjustmentDate = a.AdjustmentDate, Reason = a.Reason,
                RejectionReason = a.RejectionReason,
                Lines = a.Lines.OrderBy(l => l.Id).Select(l => new AdjustmentLineEditDto { ProductId = l.ProductId, Quantity = l.Quantity, UnitCost = l.UnitCost }).ToList()
            };
        }

        public async Task<int> SaveAdjustmentAsync(AdjustmentEditDto dto)
        {
            Require(PurchaseInventoryPermissions.AdjustmentManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var lines = dto.Lines.Where(l => l.ProductId != 0).Select(l => new AdjustmentLineInput(l.ProductId, l.Quantity, l.UnitCost)).ToList();
            await CheckWarehouseAsync(dto.WarehouseId);
            await CheckProductsAsync(lines.Select(l => l.ProductId).ToList());

            return await InTransactionAsync(async () =>
            {
                StockAdjustment adjustment;
                if (dto.Id == 0)
                {
                    var number = await DocumentNumbers.NextAsync(_uow, "ADJ", "ADJ", today, by);
                    adjustment = StockAdjustment.Create(number, dto.WarehouseId, dto.AdjustmentDate, dto.Reason, today, by);
                    await _uow.StockAdjustments.AddAsync(adjustment);
                }
                else
                {
                    adjustment = await LoadAdjustmentAsync(dto.Id);
                    // Someone who edits another person's draft must not then be able to approve it as an outsider.
                    if (!string.Equals(adjustment.CreatedBy, by, StringComparison.OrdinalIgnoreCase))
                        throw new PiDomainException("Only the person who prepared this adjustment can change it. Cancel it and prepare a new one.");
                    adjustment.SetHeader(dto.WarehouseId, dto.AdjustmentDate, dto.Reason, today, by);
                }
                adjustment.SetLines(lines, by);
                await _uow.SaveChangesAsync();
                return adjustment.Id;
            });
        }

        public async Task SubmitAdjustmentAsync(int id)
        {
            Require(PurchaseInventoryPermissions.AdjustmentManage);
            await InTransactionAsync(async () =>
            {
                var adjustment = await LoadAdjustmentAsync(id);
                adjustment.Submit(_user.UserName, DateTime.UtcNow);
                return adjustment.Id;
            });
        }

        public async Task ApproveAdjustmentAsync(int id)
        {
            Require(PurchaseInventoryPermissions.AdjustmentApprove);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var adjustment = await LoadAdjustmentAsync(id);
                adjustment.Approve(by, _user.HasPermission(PurchaseInventoryPermissions.SelfApprove), DateTime.UtcNow);
                var products = await ProductsAsync(adjustment.Lines.Select(l => l.ProductId));
                foreach (var line in adjustment.Lines.OrderBy(l => l.Id))
                {
                    var code = products[line.ProductId].Code;
                    var balance = await StockLedger.BalanceAsync(_uow, line.ProductId, adjustment.WarehouseId, by);
                    var correction = 0m;
                    if (line.Quantity > 0)
                    {
                        // No cost given: value the added goods like the ones already there.
                        if (line.UnitCost == 0) line.UnitCost = balance.AverageCost;
                        if (line.UnitCost == 0) throw new PiDomainException($"Enter a unit cost for {code}: there is no stock to take an average from.");
                        correction = balance.ShortfallCorrection(line.Quantity, Math.Round(line.Quantity * line.UnitCost, 2, MidpointRounding.AwayFromZero));
                        line.Value = balance.Receive(line.Quantity, line.UnitCost);
                    }
                    else
                    {
                        await StockLedger.RequireNotBackdatedAsync(_uow, line.ProductId, adjustment.WarehouseId, adjustment.AdjustmentDate, code);
                        line.UnitCost = balance.AverageCost;
                        line.Value = -balance.Issue(-line.Quantity, code);
                    }
                    await StockLedger.RecordAsync(_uow, balance, line.Quantity > 0 ? StockMovementType.AdjustmentIn : StockMovementType.AdjustmentOut,
                        adjustment.AdjustmentDate, line.Quantity, line.UnitCost, line.Value, adjustment.Id, adjustment.Number, by);
                    await StockLedger.CorrectShortfallAsync(_uow, balance, correction, adjustment.AdjustmentDate, adjustment.Id, adjustment.Number, by);
                }
                return adjustment.Id;
            });
        }

        public async Task RejectAdjustmentAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.AdjustmentApprove);
            await InTransactionAsync(async () =>
            {
                var adjustment = await LoadAdjustmentAsync(id);
                adjustment.Reject(reason, _user.UserName);
                return adjustment.Id;
            });
        }

        public async Task CancelAdjustmentAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.AdjustmentManage);
            await InTransactionAsync(async () =>
            {
                var adjustment = await LoadAdjustmentAsync(id);
                adjustment.Cancel(reason, _user.UserName);
                return adjustment.Id;
            });
        }
    }
}
