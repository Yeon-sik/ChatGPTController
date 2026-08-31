using System.Text.Json;

namespace YeonsikPresence.ControlTower.Services;

public interface IJsonRpcTransport : IAsyncDisposable
{
    bool IsRunning { get; }
    event Action<JsonRpcNotification>? NotificationReceived;
    event Action<string>? StderrReceived;
    event Action<Exception>? Faulted;

    Task StartAsync(CancellationToken cancellationToken = default);
    Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default);
    Task SendNotificationAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional bounded hard-stop support. The regular transport contract stays
/// unchanged so existing Control Tower readers do not need lifecycle logic.
/// </summary>
public interface IHardStopJsonRpcTransport
{
    Task<bool> HardStopAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

public sealed record JsonRpcNotification(string Method, JsonElement Parameters);

public sealed class JsonRpcException : Exception
{
    public JsonRpcException(int? code, string message, JsonElement? data = null)
        : base(message)
    {
        Code = code;
        DataElement = data;
    }

    public int? Code { get; }
    public JsonElement? DataElement { get; }
}
