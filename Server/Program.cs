using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

// Чат-сервер на WebSocket.
// Render дозволяє тільки HTTP/WebSocket, тому замість UDP використовуємо WebSocket-підключення.
// Порт беремо зі змінної середовища PORT (її виставляє Render).
var builder = WebApplication.CreateBuilder(args);
string port = Environment.GetEnvironmentVariable("PORT") ?? "10000";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var app = builder.Build();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });

var clients = new ConcurrentDictionary<Guid, ChatClient>();

app.MapGet("/", () => $"Chat server is running. Connected clients: {clients.Count}. WebSocket endpoint: /ws");
app.MapGet("/health", () => Results.Ok("ok"));

app.Map("/ws", async (HttpContext context) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("Expected a WebSocket request");
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var client = new ChatClient(socket);
    clients[client.Id] = client;
    Console.WriteLine($"[+] Клієнт підключився ({clients.Count} онлайн)");

    try
    {
        var buffer = new byte[4096];
        while (socket.State == WebSocketState.Open)
        {
            // повідомлення може прийти кількома фрагментами
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, context.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close) break;
            if (result.MessageType != WebSocketMessageType.Text) continue;

            string message = Encoding.UTF8.GetString(ms.ToArray());
            Console.WriteLine($"Отримано: {message}");

            // розсилаємо всім, крім відправника
            foreach (var other in clients.Values)
            {
                if (other.Id == client.Id) continue;
                await other.SendAsync(message);
            }
        }
    }
    catch (OperationCanceledException) { }
    catch (WebSocketException) { }
    finally
    {
        clients.TryRemove(client.Id, out _);
        Console.WriteLine($"[-] Клієнт відключився ({clients.Count} онлайн)");
        if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
        {
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
            catch { }
        }
    }
});

Console.WriteLine($"Сервер запущено на порту {port}");
app.Run();

// Обгортка над сокетом: SendAsync не можна викликати паралельно, тому блокуємо відправку.
class ChatClient
{
    private readonly WebSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public Guid Id { get; } = Guid.NewGuid();

    public ChatClient(WebSocket socket) => _socket = socket;

    public async Task SendAsync(string message)
    {
        if (_socket.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(message);
        await _sendLock.WaitAsync();
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch (WebSocketException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            _sendLock.Release();
        }
    }
}
