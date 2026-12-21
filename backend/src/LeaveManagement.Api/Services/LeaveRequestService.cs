using LeaveManagement.Api.Data;
using LeaveManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LeaveManagement.Api.Services;

public interface ILeaveRequestService
{
    List<LeaveRequestDto> GetAll();
    List<LeaveRequestDto> Search(string? name);
    ServiceResult<LeaveRequestDto> Create(CreateLeaveRequestDto dto);
    Task<ServiceResult<LeaveRequestDto>> ApproveAsync(int id);
}

public class LeaveRequestService : ILeaveRequestService
{
    private readonly LeaveDbContext _db;

    public LeaveRequestService(LeaveDbContext db)
    {
        _db = db;
    }

    public List<LeaveRequestDto> GetAll()
    {
        return ProjectToDtos(_db.LeaveRequests.AsNoTracking());
    }

    // Finds requests whose employee name contains the given text.
    // An empty or whitespace-only name means "no filter" and returns everything, like GetAll.
    // The name is only ever used as a LINQ argument, so EF Core sends it as a query parameter.
    public List<LeaveRequestDto> Search(string? name)
    {
        var query = _db.LeaveRequests.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(name))
        {
            var term = name.Trim();
            query = query.Where(r => r.Employee != null && r.Employee.Name.Contains(term));
        }

        return ProjectToDtos(query);
    }

    private static List<LeaveRequestDto> ProjectToDtos(IQueryable<LeaveRequest> query)
    {
        return query
            .OrderByDescending(r => r.StartDate)
            .Select(r => new LeaveRequestDto
            {
                Id = r.Id,
                EmployeeId = r.EmployeeId,
                Employee = r.Employee == null
                    ? null
                    : new EmployeeSummaryDto { Id = r.Employee.Id, Name = r.Employee.Name },
                Type = r.Type,
                StartDate = r.StartDate,
                EndDate = r.EndDate,
                Status = r.Status,
                Days = r.Days
            })
            .ToList();
    }

    public ServiceResult<LeaveRequestDto> Create(CreateLeaveRequestDto dto)
    {
        if (dto.EndDate < dto.StartDate)
            return ServiceResult<LeaveRequestDto>.ValidationError("End date cannot be before start date");

        var employee = _db.Employees.FirstOrDefault(e => e.Id == dto.EmployeeId);
        if (employee == null)
            return ServiceResult<LeaveRequestDto>.NotFound("Employee not found");

        var days = (dto.EndDate - dto.StartDate).Days + 1;

        // How many vacation days has the employee already used or reserved this year?
        // Approved and pending requests both count; only the year of the new request's start date.
        var used = _db.LeaveRequests
            .Where(r => r.EmployeeId == dto.EmployeeId
                        && r.Type == LeaveType.Vacation
                        && (r.Status == LeaveStatus.Approved || r.Status == LeaveStatus.Pending)
                        && r.StartDate.Year == dto.StartDate.Year)
            .Sum(r => r.Days);

        // Make sure the request does not exceed the quota.
        if (dto.Type == LeaveType.Vacation && used + days > employee.AnnualQuota)
            return ServiceResult<LeaveRequestDto>.ValidationError("Not enough vacation balance");

        var request = new LeaveRequest
        {
            EmployeeId = dto.EmployeeId,
            Type = dto.Type,
            StartDate = dto.StartDate,
            EndDate = dto.EndDate,
            Days = days,
            Status = LeaveStatus.Pending
        };

        _db.LeaveRequests.Add(request);
        _db.SaveChanges();

        return ServiceResult<LeaveRequestDto>.Success(new LeaveRequestDto
        {
            Id = request.Id,
            EmployeeId = request.EmployeeId,
            Employee = new EmployeeSummaryDto { Id = employee.Id, Name = employee.Name },
            Type = request.Type,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Status = request.Status,
            Days = request.Days
        });
    }

    // Approves a pending request.
    // NotFound if it doesn't exist, Conflict if it is not Pending (or someone else changed it first),
    // ValidationError if approving would exceed the employee's yearly vacation quota.
    public async Task<ServiceResult<LeaveRequestDto>> ApproveAsync(int id)
    {
        // AsNoTracking: ExecuteUpdateAsync bypasses the change tracker, so never keep a stale copy around.
        var request = await _db.LeaveRequests
            .AsNoTracking()
            .Include(r => r.Employee)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (request == null)
            return ServiceResult<LeaveRequestDto>.NotFound("Leave request not found");

        if (request.Status != LeaveStatus.Pending)
            return ServiceResult<LeaveRequestDto>.Conflict($"Leave request is already {request.Status}");

        // Re-check the quota. Pending requests already count toward the quota at creation, so
        // approving one can't normally push the total over. This only matters if the employee's
        // quota was lowered after the request was created.
        // Only already-approved days count here; this request's own days are added explicitly.
        if (request.Type == LeaveType.Vacation && request.Employee != null)
        {
            var approved = await _db.LeaveRequests
                .Where(r => r.EmployeeId == request.EmployeeId
                            && r.Id != request.Id
                            && r.Type == LeaveType.Vacation
                            && r.Status == LeaveStatus.Approved
                            && r.StartDate.Year == request.StartDate.Year)
                .SumAsync(r => r.Days);

            if (approved + request.Days > request.Employee.AnnualQuota)
                return ServiceResult<LeaveRequestDto>.ValidationError("Not enough vacation balance");
        }

        // Atomic compare-and-set: only one concurrent caller can flip Pending -> Approved.
        var updated = await _db.LeaveRequests
            .Where(r => r.Id == id && r.Status == LeaveStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, LeaveStatus.Approved));

        if (updated == 0)
            return ServiceResult<LeaveRequestDto>.Conflict("Leave request was changed by someone else");

        request.Status = LeaveStatus.Approved;
        return ServiceResult<LeaveRequestDto>.Success(new LeaveRequestDto
        {
            Id = request.Id,
            EmployeeId = request.EmployeeId,
            Employee = request.Employee == null
                ? null
                : new EmployeeSummaryDto { Id = request.Employee.Id, Name = request.Employee.Name },
            Type = request.Type,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Status = request.Status,
            Days = request.Days
        });
    }
}
