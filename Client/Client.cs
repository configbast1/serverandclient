using System.Net.WebSockets;
using System.Text;

// Консольний клієнт чату.
// Запуск: dotnet run -- <ім'я> [адреса сервера]
// Приклад: dotnet run -- Vlad wss://your-app.onrender.com/ws
class Client
{
    private const string DefaultUrl = "ws://localhost:10000/ws";

    static async Task Main(string[] args)
    {
        string username = args.Length > 0 ? args[0] : "user" + Random.Shared.Next(100, 999);
        string url = args.Length > 1 ? args[1] : (Environment.GetEnvironmentVariable("SERVER_URL") ?? DefaultUrl);

        Console.OutputEncoding = Encoding.UTF8;
        using var socket = new ClientWebSocket();

        Console.WriteLine($"Підключення до {url} ...");
        try
        {
            // безкоштовний Render "засинає", перше підключення може тривати до хвилини
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await socket.ConnectAsync(new Uri(url), cts.Token);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Не вдалося підключитися: {ex.Message}");
            return;
        }

        Console.WriteLine($"Клієнт {username} підключений. Пишіть повідомлення (exit - вихід):");
        var receiveTask = ReceiveLoop(socket);

        while (socket.State == WebSocketState.Open)
        {
            string? input = Console.ReadLine();
            if (input == null || input.Trim().ToLower() == "exit") break;
            if (string.IsNullOrWhiteSpace(input)) continue;

            byte[] data = Encoding.UTF8.GetBytes($"{username}: {input}");
            await socket.SendAsync(data, WebSocketMessageType.Text, true, CancellationToken.None);
        }

        if (socket.State == WebSocketState.Open)
        {
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        await receiveTask;
    }

    private static async Task ReceiveLoop(ClientWebSocket socket)
    {
        var buffer = new byte[4096];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                Console.WriteLine(Encoding.UTF8.GetString(ms.ToArray()));
            }
        }
        catch (WebSocketException)
        {
            Console.WriteLine("З'єднання з сервером розірвано.");
        }
    }
}
