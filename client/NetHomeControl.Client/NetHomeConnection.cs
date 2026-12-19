using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace NetHomeControl.Client;

public sealed class NetHomeConnection : IAsyncDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly TimeSpan _timeout;
    private readonly TcpClient _client = new();
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public NetHomeConnection(string host, int port, TimeSpan timeout)
    {
        _host = host;
        _port = port;
        _timeout = timeout;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            await _client.ConnectAsync(_host, _port, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Hết thời gian kết nối đến {_host}:{_port}.");
        }

        var stream = _client.GetStream();
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        _reader = new StreamReader(stream, utf8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        _writer = new StreamWriter(stream, utf8, bufferSize: 1024, leaveOpen: true) { NewLine = "\n", AutoFlush = true };
    }

    public async Task<JsonObject> RequestAsync(
        string command,
        JsonObject? fields = null,
        CancellationToken cancellationToken = default)
    {
        if (_reader is null || _writer is null)
            throw new InvalidOperationException("Chưa kết nối đến server.");

        var requestId = $"client-{Guid.NewGuid():N}";
        var request = new JsonObject
        {
            ["cmd"] = command,
            ["req_id"] = requestId,
        };
        if (fields is not null)
        {
            foreach (var field in fields)
                request[field.Key] = field.Value?.DeepClone();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            await _writer.WriteLineAsync(request.ToJsonString().AsMemory(), timeout.Token);
            var line = await _reader.ReadLineAsync(timeout.Token);
            if (line is null)
                throw new IOException("Server đã đóng kết nối.");

            JsonObject? response;
            try
            {
                response = JsonNode.Parse(line) as JsonObject;
            }
            catch (System.Text.Json.JsonException exception)
            {
                throw new ProtocolException("Server trả về JSON không hợp lệ.", exception);
            }

            if (response is null)
                throw new ProtocolException("Phản hồi phải là một đối tượng JSON.");

            var expectedCommand = $"{command}_ACK";
            if (response["cmd"]?.GetValue<string>() != expectedCommand)
                throw new ProtocolException($"Mong đợi cmd={expectedCommand} trong phản hồi.");
            if (response["req_id"]?.GetValue<string>() != requestId)
                throw new ProtocolException($"req_id phản hồi không khớp: {requestId}.");

            if (response["ok"]?.GetValue<bool>() == false)
            {
                var error = response["error"];
                var code = error is JsonObject errorObject
                    ? errorObject["code"]?.GetValue<string>() ?? "SERVER_ERROR"
                    : "SERVER_ERROR";
                var message = error is JsonObject details
                    ? details["message"]?.GetValue<string>() ?? "Yêu cầu thất bại."
                    : error?.GetValue<string>() ?? "Yêu cầu thất bại.";
                throw new ServerException(code, message);
            }

            return response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Hết thời gian chờ phản hồi từ server.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_reader is not null)
            await _reader.DisposeAsync();
        if (_writer is not null)
            await _writer.DisposeAsync();
        _client.Dispose();
    }
}

public sealed class ProtocolException : Exception
{
    public ProtocolException(string message, Exception? innerException = null) : base(message, innerException) { }
}

public sealed class ServerException : Exception
{
    public string Code { get; }

    public ServerException(string code, string message) : base(message) => Code = code;
}
