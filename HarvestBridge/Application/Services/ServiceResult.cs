namespace HarvestBridge.Application.Services
{
    // Either data (success) or an error with an HTTP status code.
    public class ServiceResult<T>
    {
        public int StatusCode { get; init; }
        public string? ErrorCode { get; init; }
        public string? Message { get; init; }
        public T? Data { get; init; }

        public bool IsSuccess => StatusCode < 400;

        public static ServiceResult<T> Ok(T data, int statusCode = 200) =>
            new() { StatusCode = statusCode, Data = data };

        public static ServiceResult<T> Fail(int statusCode, string errorCode, string message) =>
            new() { StatusCode = statusCode, ErrorCode = errorCode, Message = message };
    }
}