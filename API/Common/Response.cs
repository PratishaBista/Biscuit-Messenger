namespace API.Common;

/// <summary>Envelope for every REST response: { isSuccess, data, error, message }.</summary>
public sealed class Response<T>
{
    public bool IsSuccess { get; init; }
    public T? Data { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }

    public static Response<T> Success(T data, string? message = null) =>
        new() { IsSuccess = true, Data = data, Message = message };

    public static Response<T> Failure(string error) =>
        new() { IsSuccess = false, Error = error };
}
