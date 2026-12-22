using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Core.Contracts.Hrm;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Repositories;
using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    /// <summary>
    /// Monthly salary sheets per project, and staff advances recovered from them. Posting sends a draft journal (source
    /// "Construction", keys "SAL:{id}" and "ADV:{id}"); the accounts come from <see cref="ConstructionSetting"/>. People are HRM
    /// employees (through <see cref="IEmployeeLookup"/>) or, for someone not in HRM, just a name.
    /// </summary>
    public interface ISalaryService
    {
        Task<List<SalarySheetListItemDto>> ListSheetsAsync(int? projectId = null, int? year = null, SalarySheetStatus? status = null);
        Task<SalarySheetDetailsDto?> GetSheetAsync(int id);
        /// <summary>A new sheet, with the people and salaries of the project's latest earlier sheet.</summary>
        Task<SalarySheetEditDto> NewSheetAsync(int projectId, int year, int month);
        Task<SalarySheetEditDto?> GetSheetForEditAsync(int id);
        Task<int> SaveSheetAsync(SalarySheetEditDto dto);
        Task PostSheetAsync(int id);
        Task SendSheetAsync(int id);
        Task CancelSheetAsync(int id, string reason);
        Task ReverseSheetAsync(int id, string reason);

        Task<List<StaffAdvanceDto>> ListAdvancesAsync(int? projectId = null, SalarySheetStatus? status = null, string? term = null);
        Task<StaffAdvanceDto?> GetAdvanceAsync(int id);
        Task<int> SaveAdvanceAsync(StaffAdvanceDto dto);
        Task PostAdvanceAsync(int id);
        Task SendAdvanceAsync(int id);
        Task CancelAdvanceAsync(int id, string reason);
        Task ReverseAdvanceAsync(int id, string reason);
        /// <summary>Advances given and deducted per person (posted only), people who still owe first.</summary>
        Task<List<AdvanceBalanceDto>> AdvanceBalancesAsync();

        Task<SalaryFormOptions> FormOptionsAsync(int? keepProjectId = null);
    }

    public class SalaryService : ISalaryService
    {
        public static string SheetKey(int id) => $"SAL:{id}";
        public static string AdvanceKey(int id) => $"ADV:{id}";

        private readonly IConstructionUnitOfWork _uow;
        private readonly IConstructionUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;
        private readonly IEmployeeLookup? _employees;

        public SalaryService(IConstructionUnitOfWork uow, IConstructionUserContext user, IPurchaseAccountingGateway? accounting = null,
            IEmployeeLookup? employees = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
            _employees = employees;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new ConstructionDomainException("You do not have permission to do this.");
        }

        private Task<T> InTransactionAsync<T>(Func<Task<T>> operation) => ConstructionPosting.InTransactionAsync(_uow, operation);

        private async Task<Dictionary<int, Project>> ProjectsAsync() =>
            await _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted).ToDictionaryAsync(p => p.Id);

        private static string Label(Dictionary<int, Project> projects, int id) =>
            projects.TryGetValue(id, out var p) ? $"{p.Code} - {p.Name}" : $"Project #{id}";

        /// <summary>A person: the HRM employee, else the name.</summary>
        internal static string PersonKey(int? employeeId, string? name) => employeeId is int e ? $"E:{e}" : $"N:{(name ?? "").Trim().ToUpperInvariant()}";

        public async Task<SalaryFormOptions> FormOptionsAsync(int? keepProjectId = null) => new()
        {
            Projects = (await ProjectsAsync()).Values.Where(p => p.IsOpen || p.Id == keepProjectId).OrderBy(p => p.Code)
                .Select(p => new ProjectLookupDto(p.Id, p.Code, p.Name, p.WarehouseId, p.Status.ToString(), p.IsActive)).ToList(),
            Employees = _employees is null ? Array.Empty<EmployeeLookupDto>() : await _employees.ListAsync(),
            CashAccounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync()
        };

        private async Task<string> CheckCashAccountAsync(string? code)
        {
            var c = (code ?? "").Trim();
            if (_accounting is null || c.Length == 0) return c;
            return (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, c, StringComparison.OrdinalIgnoreCase))?.Code
                   ?? throw new ConstructionDomainException($"Account {c} is not an active cash or bank account.");
        }

        private async Task<string?> CashNameAsync(string code) => _accounting is null ? null
            : (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, code, StringComparison.OrdinalIgnoreCase))?.Name;

        /// <summary>HRM people must exist; an empty name takes the employee's name (and designation).</summary>
        private async Task<(string Name, string? Designation)> ResolvePersonAsync(int? employeeId, string? name, string? designation)
        {
            if (employeeId is not int id || id <= 0) return ((name ?? "").Trim(), designation);
            if (_employees is null) throw new ConstructionDomainException("HRM employees are not available.");
            var e = await _employees.GetAsync(id) ?? throw new ConstructionDomainException("An employee on the entry was not found in HRM.");
            return (string.IsNullOrWhiteSpace(name) ? e.Name : name.Trim(), string.IsNullOrWhiteSpace(designation) ? e.Designation : designation);
        }

        private async Task<ConstructionSetting> RequireSettingsAsync(bool sheet)
        {
            var s = await _uow.ConstructionSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            if (s is null || string.IsNullOrWhiteSpace(s.StaffAdvanceAccount) || (sheet && string.IsNullOrWhiteSpace(s.SalaryAccount)))
                throw new ConstructionDomainException("Set the site staff salary and staff advances accounts in Construction settings first.");
            return s;
        }

        // ================================================================== advance balances

        private Task<Dictionary<string, AdvanceBalanceDto>> BalancesAsync() => AdvanceBalancesAsync(_uow);

        /// <summary>Posted advances given and deducted per person (<see cref="PersonKey"/>), on every project.</summary>
        internal static async Task<Dictionary<string, AdvanceBalanceDto>> AdvanceBalancesAsync(IConstructionUnitOfWork uow)
        {
            var given = await uow.StaffAdvances.Query().AsNoTracking().Where(a => !a.IsDeleted && a.Status == SalarySheetStatus.Posted)
                .Select(a => new { a.EmployeeId, a.Name, a.Amount }).ToListAsync();
            var deducted = await uow.SalarySheets.Query().AsNoTracking().Where(s => !s.IsDeleted && s.Status == SalarySheetStatus.Posted)
                .SelectMany(s => s.Lines).Where(l => l.AdvanceDeduction > 0).Select(l => new { l.EmployeeId, l.Name, l.AdvanceDeduction }).ToListAsync();
            var result = new Dictionary<string, AdvanceBalanceDto>();
            AdvanceBalanceDto Of(int? employeeId, string name)
            {
                var key = PersonKey(employeeId, name);
                if (!result.TryGetValue(key, out var b)) result[key] = b = new AdvanceBalanceDto { EmployeeId = employeeId, Name = name };
                return b;
            }
            foreach (var a in given) Of(a.EmployeeId, a.Name).Given += a.Amount;
            foreach (var d in deducted) Of(d.EmployeeId, d.Name).Deducted += d.AdvanceDeduction;
            return result;
        }

        public async Task<List<AdvanceBalanceDto>> AdvanceBalancesAsync() =>
            (await BalancesAsync()).Values.OrderByDescending(b => b.Outstanding != 0).ThenBy(b => b.Name).ToList();

        // ================================================================== sheets

        public async Task<List<SalarySheetListItemDto>> ListSheetsAsync(int? projectId = null, int? year = null, SalarySheetStatus? status = null)
        {
            var q = _uow.SalarySheets.Query().AsNoTracking().Include(s => s.Lines).Where(s => !s.IsDeleted);
            if (projectId is int p) q = q.Where(s => s.ProjectId == p);
            if (year is int y) q = q.Where(s => s.Year == y);
            if (status is SalarySheetStatus st) q = q.Where(s => s.Status == st);
            var rows = await q.OrderByDescending(s => s.Year).ThenByDescending(s => s.Month).ThenBy(s => s.ProjectId).Take(500).ToListAsync();
            var projects = await ProjectsAsync();
            return rows.Select(s => new SalarySheetListItemDto
            {
                Id = s.Id, Number = s.Number, ProjectId = s.ProjectId, ProjectLabel = Label(projects, s.ProjectId), Year = s.Year, Month = s.Month,
                PaymentDate = s.PaymentDate, People = s.Lines.Count, Gross = s.Gross, Net = s.Net, Status = s.Status
            }).ToList();
        }

        private static SalaryLineDto ToDto(SalarySheetLine l, Dictionary<string, AdvanceBalanceDto> balances) => new()
        {
            EmployeeId = l.EmployeeId, Name = l.Name, Designation = l.Designation, Gross = l.Gross, AdvanceDeduction = l.AdvanceDeduction,
            OtherDeduction = l.OtherDeduction, Net = l.Net, Remarks = l.Remarks,
            AdvanceOutstanding = balances.GetValueOrDefault(PersonKey(l.EmployeeId, l.Name))?.Outstanding ?? 0
        };

        public async Task<SalarySheetDetailsDto?> GetSheetAsync(int id)
        {
            var s = await _uow.SalarySheets.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (s is null) return null;
            var balances = await BalancesAsync();
            var dto = new SalarySheetDetailsDto
            {
                Id = s.Id, Number = s.Number, ProjectId = s.ProjectId, ProjectLabel = Label(await ProjectsAsync(), s.ProjectId), Year = s.Year, Month = s.Month,
                PaymentDate = s.PaymentDate, PaymentAccountCode = s.PaymentAccountCode, PaymentAccountName = await CashNameAsync(s.PaymentAccountCode),
                Notes = s.Notes, Status = s.Status, Gross = s.Gross, AdvanceDeducted = s.AdvanceDeducted, OtherDeducted = s.OtherDeducted, Net = s.Net,
                CreatedBy = s.CreatedBy, PostedBy = s.PostedBy, PostedAt = s.PostedAt, CancelReason = s.CancelReason, ReversalReason = s.ReversalReason,
                AccountingConnected = _accounting is not null,
                Lines = s.Lines.OrderBy(l => l.LineNo).Select(l => ToDto(l, balances)).ToList()
            };
            await FillSheetAdvancesAsync(s.Id, s.Year, s.Month, s.PaymentDate, dto.Lines);
            if (s.Status is SalarySheetStatus.Posted or SalarySheetStatus.Reversed && await ConstructionPosting.FindVoucherAsync(_accounting, SheetKey(s.Id)) is { } v)
                (dto.VoucherId, dto.VoucherNo, dto.VoucherStatus) = (v.VoucherId, v.VoucherNo, v.Status);
            return dto;
        }

        /// <summary>
        /// Each line's advances as the sheet sees them: taken in its month, and owed before its cut (posted advances dated up to
        /// the payment date, less the cuts of posted sheets before this one, on every project).
        /// </summary>
        private async Task FillSheetAdvancesAsync(int sheetId, int year, int month, DateTime paymentDate, List<SalaryLineDto> lines)
        {
            var monthStart = new DateTime(year, month, 1);
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            var period = year * 12 + month;
            var given = await _uow.StaffAdvances.Query().AsNoTracking()
                .Where(a => !a.IsDeleted && a.Status == SalarySheetStatus.Posted && a.AdvanceDate <= paymentDate)
                .Select(a => new { a.EmployeeId, a.Name, a.Amount, a.AdvanceDate }).ToListAsync();
            var cut = await _uow.SalarySheets.Query().AsNoTracking()
                .Where(x => !x.IsDeleted && x.Status == SalarySheetStatus.Posted && x.Id != sheetId
                            && (x.Year * 12 + x.Month < period || (x.Year * 12 + x.Month == period && x.Id < sheetId)))
                .SelectMany(x => x.Lines).Where(l => l.AdvanceDeduction > 0).Select(l => new { l.EmployeeId, l.Name, l.AdvanceDeduction }).ToListAsync();
            foreach (var line in lines)
            {
                var key = PersonKey(line.EmployeeId, line.Name);
                var mine = given.Where(a => PersonKey(a.EmployeeId, a.Name) == key).ToList();
                line.AdvanceTakenInMonth = mine.Where(a => a.AdvanceDate >= monthStart && a.AdvanceDate <= monthEnd).Sum(a => a.Amount);
                line.AdvanceOwedBefore = mine.Sum(a => a.Amount) - cut.Where(c => PersonKey(c.EmployeeId, c.Name) == key).Sum(c => c.AdvanceDeduction);
            }
        }

        public async Task<SalarySheetEditDto> NewSheetAsync(int projectId, int year, int month)
        {
            var dto = new SalarySheetEditDto { ProjectId = projectId, Year = year, Month = month };
            if (month is >= 1 and <= 12 && year is >= 2000 and <= 2100)
            {
                var start = new DateTime(year, month, 1);
                dto.PaymentDate = DateTime.Today >= start ? (DateTime.Today <= start.AddMonths(1).AddDays(-1) ? DateTime.Today : start.AddMonths(1).AddDays(-1)) : start;
                var period = year * 12 + month;
                var previous = await _uow.SalarySheets.Query().AsNoTracking().Include(s => s.Lines)
                    .Where(s => !s.IsDeleted && s.ProjectId == projectId && (s.Status == SalarySheetStatus.Posted || s.Status == SalarySheetStatus.Draft)
                                && s.Year * 12 + s.Month < period)
                    .OrderByDescending(s => s.Year).ThenByDescending(s => s.Month).FirstOrDefaultAsync();
                var balances = await BalancesAsync();
                if (previous is not null)
                {
                    dto.CopiedFrom = $"{previous.Number} ({previous.Period})";
                    dto.PaymentAccountCode = previous.PaymentAccountCode;
                    dto.Lines = previous.Lines.OrderBy(l => l.LineNo).Select(l =>
                    {
                        var line = ToDto(l, balances);
                        line.OtherDeduction = 0;
                        line.Remarks = null;
                        return line;
                    }).ToList();
                }

                // People who owe an advance taken on this project and are not on the sheet yet: added with their advance.
                var onSheet = dto.Lines.Select(l => PersonKey(l.EmployeeId, l.Name)).ToHashSet();
                var advanced = await _uow.StaffAdvances.Query().AsNoTracking()
                    .Where(a => !a.IsDeleted && a.Status == SalarySheetStatus.Posted && a.ProjectId == projectId)
                    .OrderBy(a => a.AdvanceDate).ThenBy(a => a.Id).Select(a => new { a.EmployeeId, a.Name }).ToListAsync();
                foreach (var g in advanced.GroupBy(a => PersonKey(a.EmployeeId, a.Name)))
                {
                    var owed = balances.GetValueOrDefault(g.Key)?.Outstanding ?? 0;
                    if (owed <= 0 || !onSheet.Add(g.Key)) continue;
                    var person = g.Last();
                    dto.Lines.Add(new SalaryLineDto { EmployeeId = person.EmployeeId, Name = person.Name, AdvanceOutstanding = owed, AddedForAdvance = true });
                }

                // The advance cut starts at what each person owes (not more than the salary, when it is known).
                foreach (var line in dto.Lines)
                {
                    line.AdvanceDeduction = line.Gross > 0 ? Math.Min(line.AdvanceOutstanding, line.Gross) : line.AdvanceOutstanding;
                    line.Net = line.Gross - line.AdvanceDeduction - line.OtherDeduction;
                }
                await FillSheetAdvancesAsync(0, year, month, dto.PaymentDate, dto.Lines);
            }
            return dto;
        }

        public async Task<SalarySheetEditDto?> GetSheetForEditAsync(int id)
        {
            var dto = await GetSheetAsync(id);
            return dto is null || dto.Status != SalarySheetStatus.Draft ? null : dto;
        }

        public async Task<int> SaveSheetAsync(SalarySheetEditDto dto)
        {
            Require(ConstructionPermissions.SalaryManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            SalarySheet? saved = dto.Id == 0 ? null
                : await _uow.SalarySheets.Query().AsNoTracking().FirstOrDefaultAsync(s => s.Id == dto.Id && !s.IsDeleted)
                  ?? throw new ConstructionDomainException("The salary sheet was not found.");
            var projectId = saved?.ProjectId ?? dto.ProjectId;
            var (year, month) = saved is null ? (dto.Year, dto.Month) : (saved.Year, saved.Month);
            if (saved is null)
            {
                var project = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && !p.IsDeleted)
                              ?? throw new ConstructionDomainException("Choose the project.");
                if (!project.IsOpen) throw new ConstructionDomainException($"Project {project.Code} is closed for new salary sheets.");
                if (await _uow.SalarySheets.ExistsAsync(s => !s.IsDeleted && s.ProjectId == projectId && s.Year == year && s.Month == month
                        && (s.Status == SalarySheetStatus.Draft || s.Status == SalarySheetStatus.Posted)))
                    throw new ConstructionDomainException($"Project {project.Code} already has a salary sheet for {new DateTime(year, Math.Clamp(month, 1, 12), 1):MMMM yyyy}.");
            }

            var lines = new List<SalaryLineInput>();
            foreach (var l in dto.Lines.Where(l => l.EmployeeId is > 0 || !string.IsNullOrWhiteSpace(l.Name) || l.Gross != 0))
            {
                var (name, designation) = await ResolvePersonAsync(l.EmployeeId, l.Name, l.Designation);
                lines.Add(new SalaryLineInput(l.EmployeeId is > 0 ? l.EmployeeId : null, name, designation, l.Gross, l.AdvanceDeduction, l.OtherDeduction, l.Remarks));
            }
            var payFrom = await CheckCashAccountAsync(dto.PaymentAccountCode);

            return await InTransactionAsync(async () =>
            {
                SalarySheet sheet;
                if (saved is null)
                {
                    sheet = SalarySheet.Create(await ConstructionPosting.NextNumberAsync(_uow, "SAL", today, by), projectId, year, month, dto.PaymentDate,
                        payFrom, dto.Notes, today, by);
                    await _uow.SalarySheets.AddAsync(sheet);
                }
                else
                {
                    sheet = await LoadSheetAsync(dto.Id);
                    sheet.SetHeader(dto.PaymentDate, payFrom, dto.Notes, today, by);
                }
                sheet.SetLines(lines, by);
                await _uow.SaveChangesAsync();
                return sheet.Id;
            });
        }

        private async Task<SalarySheet> LoadSheetAsync(int id) =>
            await _uow.SalarySheets.Query().Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted)
            ?? throw new ConstructionDomainException("The salary sheet was not found.");

        public async Task PostSheetAsync(int id)
        {
            Require(ConstructionPermissions.SalaryPost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var sheet = await LoadSheetAsync(id);
                var balances = await BalancesAsync();
                foreach (var l in sheet.Lines.Where(l => l.AdvanceDeduction > 0))
                {
                    var owed = balances.GetValueOrDefault(PersonKey(l.EmployeeId, l.Name))?.Outstanding ?? 0;
                    if (l.AdvanceDeduction > owed)
                        throw new ConstructionDomainException($"{l.Name}: the advance deducted ({l.AdvanceDeduction:N2}) is more than the advance still owed ({owed:N2}).");
                }
                if (_accounting is not null) await RequireSettingsAsync(sheet: true);
                sheet.MarkPosted(by, DateTime.UtcNow);
                await _uow.SaveChangesAsync();
                await SendSheetJournalAsync(sheet);   // a refusal by Accounting undoes the posting
                return id;
            });
        }

        public async Task SendSheetAsync(int id)
        {
            Require(ConstructionPermissions.SalaryPost);
            if (_accounting is null) throw new ConstructionDomainException("Accounting is not available.");
            var sheet = await LoadSheetAsync(id);
            if (sheet.Status != SalarySheetStatus.Posted) throw new ConstructionDomainException("Only a posted sheet is sent to Accounting.");
            await SendSheetJournalAsync(sheet);
        }

        /// <summary>Dr salary (gross − other deductions, project code), Cr staff advances (advances deducted), Cr cash or bank (net).</summary>
        public static SystemVoucherRequest BuildSheetJournal(SalarySheet sheet, string projectCode, string salaryAccount, string advanceAccount)
        {
            var about = $"Salary {sheet.Period}, project {projectCode}";
            var lines = new List<SystemVoucherLine> { new(salaryAccount, sheet.Gross - sheet.OtherDeducted, 0, $"{about}, {sheet.Lines.Count} people", projectCode) };
            if (sheet.AdvanceDeducted > 0) lines.Add(new(advanceAccount, 0, sheet.AdvanceDeducted, "Advances recovered: " +
                string.Join(", ", sheet.Lines.Where(l => l.AdvanceDeduction > 0).Select(l => $"{l.Name} {l.AdvanceDeduction:N0}"))));
            if (sheet.Net > 0) lines.Add(new(sheet.PaymentAccountCode, 0, sheet.Net, "Salary paid"));
            foreach (var i in Enumerable.Range(0, lines.Count)) lines[i] = lines[i] with { Narration = ConstructionPosting.Narrate(lines[i].Narration ?? "") };
            return new SystemVoucherRequest(ConstructionPosting.Module, SheetKey(sheet.Id), sheet.PaymentDate, sheet.Number,
                ConstructionPosting.Narrate($"Salary sheet {sheet.Number}: {about}" + (sheet.Notes is null ? "" : $" ({sheet.Notes})")), lines);
        }

        private async Task SendSheetJournalAsync(SalarySheet sheet)
        {
            if (_accounting is null) return;
            var settings = await RequireSettingsAsync(sheet: true);
            var project = await _uow.Projects.Query().AsNoTracking().FirstAsync(p => p.Id == sheet.ProjectId);
            await ConstructionPosting.SendAsync(_accounting, BuildSheetJournal(sheet, project.Code, settings.SalaryAccount!, settings.StaffAdvanceAccount!));
        }

        public async Task CancelSheetAsync(int id, string reason)
        {
            Require(ConstructionPermissions.SalaryManage);
            var sheet = await LoadSheetAsync(id);
            sheet.Cancel(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        public async Task ReverseSheetAsync(int id, string reason)
        {
            Require(ConstructionPermissions.SalaryPost);
            await ConstructionPosting.RequireNoLiveVoucherAsync(_accounting, SheetKey(id), "salary sheet");
            var sheet = await LoadSheetAsync(id);
            sheet.MarkReversed(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        // ================================================================== advances

        private StaffAdvanceDto ToDto(StaffAdvance a, Dictionary<int, Project> projects) => new()
        {
            Id = a.Id, Number = a.Number, ProjectId = a.ProjectId, ProjectLabel = Label(projects, a.ProjectId), EmployeeId = a.EmployeeId, Name = a.Name,
            AdvanceDate = a.AdvanceDate, Amount = a.Amount, PaymentAccountCode = a.PaymentAccountCode, Reason = a.Reason, Status = a.Status,
            CreatedBy = a.CreatedBy, PostedBy = a.PostedBy, PostedAt = a.PostedAt, CancelReason = a.CancelReason, ReversalReason = a.ReversalReason,
            AccountingConnected = _accounting is not null
        };

        public async Task<List<StaffAdvanceDto>> ListAdvancesAsync(int? projectId = null, SalarySheetStatus? status = null, string? term = null)
        {
            var q = _uow.StaffAdvances.Query().AsNoTracking().Where(a => !a.IsDeleted);
            if (projectId is int p) q = q.Where(a => a.ProjectId == p);
            if (status is SalarySheetStatus s) q = q.Where(a => a.Status == s);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(a => a.Number.Contains(t) || a.Name.Contains(t) || (a.Reason != null && a.Reason.Contains(t)));
            }
            var rows = await q.OrderByDescending(a => a.AdvanceDate).ThenByDescending(a => a.Id).Take(500).ToListAsync();
            var projects = await ProjectsAsync();
            return rows.Select(a => ToDto(a, projects)).ToList();
        }

        public async Task<StaffAdvanceDto?> GetAdvanceAsync(int id)
        {
            var a = await _uow.StaffAdvances.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (a is null) return null;
            var dto = ToDto(a, await ProjectsAsync());
            dto.PaymentAccountName = await CashNameAsync(a.PaymentAccountCode);
            if (a.Status is SalarySheetStatus.Posted or SalarySheetStatus.Reversed && await ConstructionPosting.FindVoucherAsync(_accounting, AdvanceKey(a.Id)) is { } v)
                (dto.VoucherId, dto.VoucherNo, dto.VoucherStatus) = (v.VoucherId, v.VoucherNo, v.Status);
            return dto;
        }

        public async Task<int> SaveAdvanceAsync(StaffAdvanceDto dto)
        {
            Require(ConstructionPermissions.SalaryManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var saved = dto.Id == 0 ? null : await _uow.StaffAdvances.Query().AsNoTracking().FirstOrDefaultAsync(a => a.Id == dto.Id && !a.IsDeleted)
                                              ?? throw new ConstructionDomainException("The advance was not found.");
            var project = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(p => p.Id == dto.ProjectId && !p.IsDeleted)
                          ?? throw new ConstructionDomainException("Choose the project.");
            if (!project.IsOpen && saved?.ProjectId != project.Id) throw new ConstructionDomainException($"Project {project.Code} is closed for new advances.");
            var (name, _) = await ResolvePersonAsync(dto.EmployeeId, dto.Name, null);
            var payFrom = await CheckCashAccountAsync(dto.PaymentAccountCode);

            return await InTransactionAsync(async () =>
            {
                StaffAdvance a;
                if (saved is null)
                {
                    a = StaffAdvance.Create(await ConstructionPosting.NextNumberAsync(_uow, "ADV", today, by), dto.ProjectId, dto.EmployeeId, name, dto.AdvanceDate,
                        dto.Amount, payFrom, dto.Reason, today, by);
                    await _uow.StaffAdvances.AddAsync(a);
                }
                else
                {
                    a = await LoadAdvanceAsync(dto.Id);
                    a.Update(dto.ProjectId, dto.EmployeeId, name, dto.AdvanceDate, dto.Amount, payFrom, dto.Reason, today, by);
                }
                await _uow.SaveChangesAsync();
                return a.Id;
            });
        }

        private async Task<StaffAdvance> LoadAdvanceAsync(int id) =>
            await _uow.StaffAdvances.Query().FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted)
            ?? throw new ConstructionDomainException("The advance was not found.");

        public async Task PostAdvanceAsync(int id)
        {
            Require(ConstructionPermissions.SalaryPost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var a = await LoadAdvanceAsync(id);
                if (_accounting is not null) await RequireSettingsAsync(sheet: false);
                a.MarkPosted(by, DateTime.UtcNow);
                await _uow.SaveChangesAsync();
                await SendAdvanceJournalAsync(a);
                return id;
            });
        }

        public async Task SendAdvanceAsync(int id)
        {
            Require(ConstructionPermissions.SalaryPost);
            if (_accounting is null) throw new ConstructionDomainException("Accounting is not available.");
            var a = await LoadAdvanceAsync(id);
            if (a.Status != SalarySheetStatus.Posted) throw new ConstructionDomainException("Only a posted advance is sent to Accounting.");
            await SendAdvanceJournalAsync(a);
        }

        private async Task SendAdvanceJournalAsync(StaffAdvance a)
        {
            if (_accounting is null) return;
            var settings = await RequireSettingsAsync(sheet: false);
            var project = await _uow.Projects.Query().AsNoTracking().FirstAsync(p => p.Id == a.ProjectId);
            var about = ConstructionPosting.Narrate($"Advance to {a.Name}, project {project.Code}" + (a.Reason is null ? "" : $": {a.Reason}"));
            await ConstructionPosting.SendAsync(_accounting, new SystemVoucherRequest(ConstructionPosting.Module, AdvanceKey(a.Id), a.AdvanceDate, a.Number, about,
                new List<SystemVoucherLine> { new(settings.StaffAdvanceAccount!, a.Amount, 0, about), new(a.PaymentAccountCode, 0, a.Amount, $"Paid to {a.Name}") }));
        }

        public async Task CancelAdvanceAsync(int id, string reason)
        {
            Require(ConstructionPermissions.SalaryManage);
            var a = await LoadAdvanceAsync(id);
            a.Cancel(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        public async Task ReverseAdvanceAsync(int id, string reason)
        {
            Require(ConstructionPermissions.SalaryPost);
            var a = await LoadAdvanceAsync(id);
            var owed = (await BalancesAsync()).GetValueOrDefault(PersonKey(a.EmployeeId, a.Name))?.Outstanding ?? 0;
            if (a.Status == SalarySheetStatus.Posted && owed < a.Amount)
                throw new ConstructionDomainException($"Part of this advance was already deducted from salary (still owed {owed:N2}). Reverse those salary sheets first.");
            await ConstructionPosting.RequireNoLiveVoucherAsync(_accounting, AdvanceKey(id), "advance");
            a.MarkReversed(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }
    }
}
