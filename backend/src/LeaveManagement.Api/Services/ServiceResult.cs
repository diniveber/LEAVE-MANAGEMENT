namespace LeaveManagement.Api.Services;

public enum ServiceResultStatus
{
    Success,
    NotFound,
    ValidationError
}

// Outcome of a service call. The controller maps the status to an HTTP status code.
public class ServiceResult<T>
{
    public ServiceResultStatus Status { get; private init; }
    public T? Value { get; private init; }
    public string? Error { get; private init; }

    public bool IsSuccess => Status == ServiceResultStatus.Success;

    public static ServiceResult<T> Success(T value) =>
        new() { Status = ServiceResultStatus.Success, Value = value };

    public static ServiceResult<T> NotFound(string error) =>
        new() { Status = ServiceResultStatus.NotFound, Error = error };

    public static ServiceResult<T> ValidationError(string error) =>
        new() { Status = ServiceResultStatus.ValidationError, Error = error };
}
