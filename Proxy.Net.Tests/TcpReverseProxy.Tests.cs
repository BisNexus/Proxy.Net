using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.None)]

namespace Proxy.Net.Tests;

public class TcpReverseProxyTests : IAsyncLifetime
{
    private readonly List<CancellationTokenSource> cts = new();

    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public async ValueTask DisposeAsync()
    {
        foreach (var c in cts)
        {
            try { c.Cancel(); } catch { }
            c.Dispose();
        }
        await Task.Delay(10);
    }

    [Fact]
    public async Task Forwards_Data_From_Client_To_Remote_Server()
    {
        // Arrange
        var payload = Encoding.UTF8.GetBytes("TestPayload123");
        var receivedTcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        var (remotePort, serverCts) = StartTestServer(async stream =>
        {
            var ms = new MemoryStream();
            var buffer = new byte[4096];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }
                ms.Write(buffer, 0, read);
                if (ms.Length >= payload.Length)
                {
                    break;
                }
            }
            receivedTcs.TrySetResult(ms.ToArray());
        });
        cts.Add(serverCts);

        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", remotePort);
        proxy.Start();
        await Task.Delay(50, TestToken); // let listener start

        // Act
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, localPort, TestToken);
            await client.GetStream().WriteAsync(payload, 0, payload.Length, TestToken);
            client.Close();
        }

        var completed = await WaitOrTimeout(receivedTcs.Task, TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(completed, "Timed out waiting for server to receive data.");
        Assert.Equal(payload, await receivedTcs.Task);

        await proxy.StopAsync();
    }

    [Fact]
    public async Task Forwards_Data_From_Remote_Server_To_Client()
    {
        // Arrange
        var message = "HelloClient!";
        var (remotePort, serverCts) = StartTestServer(async stream =>
        {
            var bytes = Encoding.UTF8.GetBytes(message);
            await stream.WriteAsync(bytes, 0, bytes.Length);
            await stream.FlushAsync();
            await Task.Delay(50);
        });
        cts.Add(serverCts);

        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", remotePort);
        proxy.Start();
        await Task.Delay(50, TestToken);

        // Act
        string received;
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, localPort, TestToken);
            var buffer = new byte[1024];
            var n = await client.GetStream().ReadAsync(buffer, 0, buffer.Length, TestToken);
            received = Encoding.UTF8.GetString(buffer, 0, n);
        }

        // Assert
        Assert.Equal(message, received);

        await proxy.StopAsync();
    }

    [Fact]
    public async Task Bidirectional_Communication_Works()
    {
        // Arrange
        var clientToServer = "Ping->Server";
        var serverToClient = "Pong->Client";
        var receivedFromClientTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var (remotePort, serverCts) = StartTestServer(async stream =>
        {
            // Read client message
            var buf = new byte[4096];
            var read = await stream.ReadAsync(buf, 0, buf.Length);
            receivedFromClientTcs.TrySetResult(Encoding.UTF8.GetString(buf, 0, read));

            // Respond
            var resp = Encoding.UTF8.GetBytes(serverToClient);
            await stream.WriteAsync(resp, 0, resp.Length);
            await stream.FlushAsync();
        });
        cts.Add(serverCts);

        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", remotePort);
        proxy.Start();
        await Task.Delay(50, TestToken);

        // Act
        string receivedFromServer;
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, localPort, TestToken);
            var outBytes = Encoding.UTF8.GetBytes(clientToServer);
            await client.GetStream().WriteAsync(outBytes, 0, outBytes.Length, TestToken);

            var buffer = new byte[4096];
            var read = await client.GetStream().ReadAsync(buffer, 0, buffer.Length, TestToken);
            receivedFromServer = Encoding.UTF8.GetString(buffer, 0, read);
        }

        var ok = await WaitOrTimeout(receivedFromClientTcs.Task, TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(ok, "Server did not receive client payload in time.");
        Assert.Equal(clientToServer, await receivedFromClientTcs.Task);
        Assert.Equal(serverToClient, receivedFromServer);

        await proxy.StopAsync();
    }

    [Fact]
    public async Task Start_Twice_Throws()
    {
        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", 65000);
        proxy.Start();
        await Task.Delay(20, TestToken);

        Assert.Throws<InvalidOperationException>(() => proxy.Start());

        await proxy.StopAsync();
    }

    [Fact]
    public async Task StopAsync_Closes_Listener()
    {
        var (remotePort, serverCts) = StartTestServer(async _ => await Task.Delay(500));
        cts.Add(serverCts);

        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", remotePort);
        proxy.Start();
        await Task.Delay(30, TestToken);

        await proxy.StopAsync();
        await Task.Delay(30, TestToken);

        bool connectSucceeded;
        try
        {
            using var c = new TcpClient();
            var connectTask = c.ConnectAsync(IPAddress.Loopback, localPort, TestToken).AsTask();
            var first = await Task.WhenAny(connectTask, Task.Delay(250, TestToken));
            connectSucceeded = first == connectTask && connectTask.IsCompletedSuccessfully;
        }
        catch
        {
            connectSucceeded = false;
        }

        Assert.False(connectSucceeded, "Connection unexpectedly succeeded after StopAsync.");
    }

    [Fact]
    public async Task Finished_Connections_Are_No_Longer_Tracked()
    {
        var (remotePort, serverCts) = StartEchoServer();
        cts.Add(serverCts);

        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", remotePort);
        proxy.Start();

        var clients = new List<TcpClient>();
        for (var i = 0; i < 5; i++)
            clients.Add(await ConnectAndEcho(localPort));

        Assert.True(await WaitUntil(() => proxy.ActiveConnectionCount == 5), "Open connections were not tracked.");

        // Closing some connections must leave the others tracked
        clients[0].Dispose();
        clients[1].Dispose();
        Assert.True(await WaitUntil(() => proxy.ActiveConnectionCount == 3), "Closed connections were not removed.");

        foreach (var client in clients)
            client.Dispose();
        Assert.True(await WaitUntil(() => proxy.ActiveConnectionCount == 0), "Closed connections were not removed.");

        await proxy.StopAsync();
    }

    [Fact]
    public async Task Failed_Connections_Are_No_Longer_Tracked()
    {
        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", GetFreePort()); // nothing listens on the remote port
        proxy.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, localPort, TestToken);
        var read = await client.GetStream().ReadAsync(new byte[1], TestToken); // returns once the proxy gives up

        Assert.Equal(0, read);
        Assert.True(await WaitUntil(() => proxy.ActiveConnectionCount == 0), "Failed connection was not removed.");

        await proxy.StopAsync();
    }

    [Fact]
    public async Task StopAsync_Closes_Active_Connections()
    {
        var (remotePort, serverCts) = StartEchoServer();
        cts.Add(serverCts);

        var localPort = GetFreePort();
        var proxy = new TcpReverseProxy(localPort, "127.0.0.1", remotePort);
        proxy.Start();

        using var client = await ConnectAndEcho(localPort);
        Assert.True(await WaitUntil(() => proxy.ActiveConnectionCount == 1), "Open connection was not tracked.");

        await proxy.StopAsync().WaitAsync(TimeSpan.FromSeconds(5), TestToken);

        Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], TestToken));
        Assert.True(await WaitUntil(() => proxy.ActiveConnectionCount == 0), "Stopped connection was not removed.");
    }

    // Helpers

    private static (int port, CancellationTokenSource cts) StartTestServer(Func<NetworkStream, Task> handler)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var cts = new CancellationTokenSource();

        _ = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(cts.Token);
                using var stream = client.GetStream();
                await handler(stream);
            }
            catch (OperationCanceledException) { }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }, cts.Token);

        return (port, cts);
    }

    private static (int port, CancellationTokenSource cts) StartEchoServer()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var cts = new CancellationTokenSource();
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var client = await listener.AcceptTcpClientAsync(token);
                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            var stream = client.GetStream();
                            await stream.CopyToAsync(stream, token);
                        }
                    });
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                listener.Stop();
            }
        });

        return (port, cts);
    }

    private static async Task<TcpClient> ConnectAndEcho(int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, TestToken);

        var message = "ping"u8.ToArray();
        var reply = new byte[message.Length];
        await client.GetStream().WriteAsync(message, TestToken);
        await client.GetStream().ReadExactlyAsync(reply, TestToken);
        Assert.Equal(message, reply);

        return client;
    }

    private static async Task<bool> WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;
            await Task.Delay(10, TestToken);
        }
        return true;
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static async Task<bool> WaitOrTimeout<TResult>(Task<TResult> task, TimeSpan timeout)
        => await Task.WhenAny(task, Task.Delay(timeout)) == task;
}