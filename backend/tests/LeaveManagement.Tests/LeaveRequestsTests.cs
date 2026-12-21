using LeaveManagement.Api.Models;
using System.Data.Common;
using LeaveManagement.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace LeaveManagement.Tests;

public class LeaveRequestsTests : IClassFixture<TestDatabase>
{
    private readonly TestDatabase _database;

    public LeaveRequestsTests(TestDatabase database)
    {
        _database = database;
    }

    [Fact]
    public void Create_WithinQuota_Succeeds()
    {
        // Arrange
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();

        var service = new LeaveRequestService(db);

        // Act: request 3 days, well within the quota.
        var result = service.Create(new CreateLeaveRequestDto
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 3, 3)
        });

        // Assert
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Single(db.LeaveRequests);
    }

    [Fact]
    public void Create_ExceedingRemainingQuota_ReturnsValidationError()
    {
        // Arrange: quota of 20 days, of which 18 are already approved (2 remaining).
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();

        db.LeaveRequests.Add(new LeaveRequest
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 18),
            Days = 18,
            Status = LeaveStatus.Approved
        });
        db.SaveChanges();

        var service = new LeaveRequestService(db);

        // Act: request 5 days, which exceeds the 2 remaining days.
        var result = service.Create(new CreateLeaveRequestDto
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 3, 5)
        });

        // Assert: rejected, and only the pre-existing request remains.
        Assert.Equal(ServiceResultStatus.ValidationError, result.Status);
        Assert.Single(db.LeaveRequests);
    }

    [Fact]
    public void Create_ExceedingQuotaWithPendingRequest_ReturnsValidationError()
    {
        // Arrange: quota of 20 days, of which 18 are reserved by a PENDING request.
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();

        db.LeaveRequests.Add(new LeaveRequest
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 1, 18),
            Days = 18,
            Status = LeaveStatus.Pending
        });
        db.SaveChanges();

        var service = new LeaveRequestService(db);

        // Act: request 5 days, which exceeds the 2 remaining days.
        var result = service.Create(new CreateLeaveRequestDto
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 3, 5)
        });

        // Assert: pending days count toward the quota, so the request is rejected.
        Assert.Equal(ServiceResultStatus.ValidationError, result.Status);
        Assert.Single(db.LeaveRequests);
    }

    [Fact]
    public void Create_WithApprovedRequestsFromPreviousYear_Succeeds()
    {
        // Arrange: 18 approved days, but in the previous year.
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();

        db.LeaveRequests.Add(new LeaveRequest
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2025, 1, 1),
            EndDate = new DateTime(2025, 1, 18),
            Days = 18,
            Status = LeaveStatus.Approved
        });
        db.SaveChanges();

        var service = new LeaveRequestService(db);

        // Act: request 5 days in 2026; last year's days must not count.
        var result = service.Create(new CreateLeaveRequestDto
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 3, 5)
        });

        // Assert: accepted and saved alongside the previous-year request.
        Assert.Equal(ServiceResultStatus.Success, result.Status);
        Assert.Equal(2, db.LeaveRequests.Count());
    }

    [Fact]
    public void Create_Success_ReturnsDtoWithEmployeeAndPendingStatus()
    {
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();

        var result = new LeaveRequestService(db).Create(new CreateLeaveRequestDto
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 3, 3)
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value!.Days);
        Assert.Equal(LeaveStatus.Pending, result.Value.Status);
        Assert.Equal("Test Emp", result.Value.Employee!.Name);
    }

    [Fact]
    public void Create_UnknownEmployee_ReturnsNotFound()
    {
        using var db = _database.NewDb();

        var result = new LeaveRequestService(db).Create(new CreateLeaveRequestDto
        {
            EmployeeId = 999,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 1),
            EndDate = new DateTime(2026, 3, 3)
        });

        Assert.Equal(ServiceResultStatus.NotFound, result.Status);
        Assert.Empty(db.LeaveRequests);
    }

    [Fact]
    public void Create_EndDateBeforeStartDate_ReturnsValidationError()
    {
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();

        var result = new LeaveRequestService(db).Create(new CreateLeaveRequestDto
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(2026, 3, 5),
            EndDate = new DateTime(2026, 3, 1)
        });

        Assert.Equal(ServiceResultStatus.ValidationError, result.Status);
        Assert.Empty(db.LeaveRequests);
    }

    [Fact]
    public void GetAll_ReturnsDtosWithEmployeeNameNewestFirst()
    {
        using var db = _database.NewDb();
        var emp = new Employee { Name = "Test Emp", AnnualQuota = 20 };
        db.Employees.Add(emp);
        db.SaveChanges();
        db.LeaveRequests.AddRange(
            new LeaveRequest { EmployeeId = emp.Id, StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 1, 1), Days = 1 },
            new LeaveRequest { EmployeeId = emp.Id, StartDate = new DateTime(2026, 6, 1), EndDate = new DateTime(2026, 6, 1), Days = 1 });
        db.SaveChanges();

        var all = new LeaveRequestService(db).GetAll();

        Assert.Equal(2, all.Count);
        Assert.Equal(new DateTime(2026, 6, 1), all[0].StartDate);
        Assert.All(all, r => Assert.Equal("Test Emp", r.Employee!.Name));
    }

    // Seeds two employees with one request each and returns the service under test.
    private static LeaveRequestService SeedForSearch(Api.Data.LeaveDbContext db)
    {
        var dana = new Employee { Name = "Dana Levi", AnnualQuota = 20 };
        var omer = new Employee { Name = "Omer Cohen", AnnualQuota = 20 };
        db.Employees.AddRange(dana, omer);
        db.SaveChanges();
        db.LeaveRequests.AddRange(
            new LeaveRequest { EmployeeId = dana.Id, StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 1, 1), Days = 1 },
            new LeaveRequest { EmployeeId = omer.Id, StartDate = new DateTime(2026, 2, 1), EndDate = new DateTime(2026, 2, 1), Days = 1 });
        db.SaveChanges();
        return new LeaveRequestService(db);
    }

    [Fact]
    public void Search_MatchesEmployeeNameSubstring_ReturnsSameDtoShapeAsGetAll()
    {
        using var db = _database.NewDb();
        var service = SeedForSearch(db);

        var results = service.Search("Dana");

        var only = Assert.Single(results);
        Assert.Equal("Dana Levi", only.Employee!.Name);
        Assert.Equal(1, only.Days);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Search_EmptyName_ReturnsEverything(string? name)
    {
        using var db = _database.NewDb();
        var service = SeedForSearch(db);

        Assert.Equal(2, service.Search(name).Count);
    }

    [Theory]
    [InlineData("' OR 1=1 --")]
    [InlineData("%' OR '1'='1")]
    [InlineData("'; DROP TABLE \"LeaveRequests\"; --")]
    public void Search_MaliciousInput_IsTreatedAsLiteralText(string malicious)
    {
        using var db = _database.NewDb();
        var service = SeedForSearch(db);

        var results = service.Search(malicious);

        // The input is just an (unmatched) name: nothing comes back, nothing is dropped.
        Assert.Empty(results);
        Assert.Equal(2, db.LeaveRequests.Count());
    }

    private static LeaveRequest SeedRequest(Api.Data.LeaveDbContext db, Employee emp, LeaveStatus status, int days = 3, int year = 2026)
    {
        var r = new LeaveRequest
        {
            EmployeeId = emp.Id,
            Type = LeaveType.Vacation,
            StartDate = new DateTime(year, 3, 1),
            EndDate = new DateTime(year, 3, 1).AddDays(days - 1),
            Days = days,
            Status = status
        };
        db.LeaveRequests.Add(r);
        db.SaveChanges();
        return r;
    }

    private static Employee SeedEmployee(Api.Data.LeaveDbContext db, int quota = 20)
    {
        var emp = new Employee { Name = "Test Emp", AnnualQuota = quota };
        db.Employees.Add(emp);
        db.SaveChanges();
        return emp;
    }

    [Fact]
    public async Task Approve_PendingRequest_SetsStatusToApproved()
    {
        using var db = _database.NewDb();
        var request = SeedRequest(db, SeedEmployee(db), LeaveStatus.Pending);

        var result = await new LeaveRequestService(db).ApproveAsync(request.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(LeaveStatus.Approved, result.Value!.Status);
        Assert.Equal("Test Emp", result.Value.Employee!.Name);
        var stored = await db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == request.Id);
        Assert.Equal(LeaveStatus.Approved, stored.Status);
    }

    [Fact]
    public async Task Approve_Twice_SecondCallReturnsConflict()
    {
        using var db = _database.NewDb();
        var request = SeedRequest(db, SeedEmployee(db), LeaveStatus.Pending);
        var service = new LeaveRequestService(db);

        var first = await service.ApproveAsync(request.Id);
        var second = await service.ApproveAsync(request.Id);

        Assert.Equal(ServiceResultStatus.Success, first.Status);
        Assert.Equal(ServiceResultStatus.Conflict, second.Status);
    }

    [Fact]
    public async Task Approve_RequestAlreadyApprovedByAnotherCaller_ReturnsConflict()
    {
        // The request is Pending when read, but flipped by someone else before our conditional
        // update runs: the WHERE Status = Pending matches 0 rows, which must surface as Conflict.
        var competitor = new ApproveBeforeUpdateInterceptor();
        using var db = _database.NewDb(competitor);
        var request = SeedRequest(db, SeedEmployee(db), LeaveStatus.Pending);
        competitor.Arm();

        var result = await new LeaveRequestService(db).ApproveAsync(request.Id);

        Assert.Equal(ServiceResultStatus.Conflict, result.Status);
        Assert.True(competitor.Fired);
        var stored = await db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == request.Id);
        Assert.Equal(LeaveStatus.Approved, stored.Status);
    }

    [Fact]
    public async Task Approve_UnknownId_ReturnsNotFound()
    {
        using var db = _database.NewDb();

        var result = await new LeaveRequestService(db).ApproveAsync(999);

        Assert.Equal(ServiceResultStatus.NotFound, result.Status);
    }

    [Theory]
    [InlineData(LeaveStatus.Approved)]
    [InlineData(LeaveStatus.Rejected)]
    public async Task Approve_NonPendingRequest_ReturnsConflictAndLeavesStatusUnchanged(LeaveStatus status)
    {
        using var db = _database.NewDb();
        var request = SeedRequest(db, SeedEmployee(db), status);

        var result = await new LeaveRequestService(db).ApproveAsync(request.Id);

        Assert.Equal(ServiceResultStatus.Conflict, result.Status);
        var stored = await db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == request.Id);
        Assert.Equal(status, stored.Status);
    }

    [Fact]
    public async Task Approve_WhenApprovedDaysWouldExceedQuota_ReturnsValidationErrorAndStaysPending()
    {
        // Quota 20: 18 days already approved, this pending request needs 5.
        using var db = _database.NewDb();
        var emp = SeedEmployee(db, quota: 20);
        SeedRequest(db, emp, LeaveStatus.Approved, days: 18);
        var pending = SeedRequest(db, emp, LeaveStatus.Pending, days: 5);

        var result = await new LeaveRequestService(db).ApproveAsync(pending.Id);

        Assert.Equal(ServiceResultStatus.ValidationError, result.Status);
        var stored = await db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == pending.Id);
        Assert.Equal(LeaveStatus.Pending, stored.Status);
    }

    [Fact]
    public async Task Approve_DoesNotCountOwnDaysOrOtherPendingRequestsTwice()
    {
        // Quota 20: this request (5) + another pending one (15) = exactly 20, nothing approved yet.
        using var db = _database.NewDb();
        var emp = SeedEmployee(db, quota: 20);
        var mine = SeedRequest(db, emp, LeaveStatus.Pending, days: 5);
        SeedRequest(db, emp, LeaveStatus.Pending, days: 15);

        var result = await new LeaveRequestService(db).ApproveAsync(mine.Id);

        Assert.True(result.IsSuccess);
    }

    // Simulates a concurrent approver: just before the service's conditional UPDATE reaches the
    // database, another caller approves the same request on the same connection. The service's
    // UPDATE ... WHERE Status = Pending then matches 0 rows.
    private sealed class ApproveBeforeUpdateInterceptor : DbCommandInterceptor
    {
        private bool _armed;
        public bool Fired { get; private set; }

        public void Arm() => _armed = true;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (_armed && !Fired && command.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                Fired = true;
                using var competing = command.Connection!.CreateCommand();
                competing.CommandText = "UPDATE \"LeaveRequests\" SET \"Status\" = 1";
                await competing.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }
}
