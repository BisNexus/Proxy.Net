# Proxy.Net

Simple TCP reverse proxy library for .NET.

Proxy.Net listens on a local port and forwards every connection to a remote host and port, passing data in both directions. It runs inside your own application, so you can start and stop a proxy from code without installing a separate proxy server.

```
client  <-->  localhost:8888 (Proxy.Net)  <-->  remote-host:80
```

## Features

- Asynchronous TCP forwarding
- Bidirectional communication
- Handles many client connections at the same time
- Works on raw TCP, so it is not tied to HTTP
- Stopping the proxy closes the listener and all active connections
- No external dependencies

## Installation

Install via NuGet:

```bash
dotnet add package Proxy.Net
```

## Usage Examples

### Basic Example

```csharp
using Proxy.Net; 
using System; 
using System.Threading.Tasks;

class Program 
{ 
    static async Task Main(string[] args) 
    { 
        int localPort = 8888; 
        string remoteHost = "example.com"; 
        int remotePort = 80;

        // Parse command-line arguments if provided
        if (args.Length >= 3)
        {
            localPort = int.Parse(args[0]);
            remoteHost = args[1];
            remotePort = int.Parse(args[2]);
        }
    
        Console.WriteLine($"Starting proxy: localhost:{localPort} → {remoteHost}:{remotePort}");
    
        var proxy = new TcpReverseProxy(localPort, remoteHost, remotePort);
    
        // Handle Ctrl+C to gracefully shut down
        Console.CancelKeyPress += async (s, e) => 
        {
            e.Cancel = true;
            Console.WriteLine("Shutting down proxy...");
            await proxy.StopAsync();
            Environment.Exit(0);
        };
    
        try
        {
            proxy.Start();
            Console.WriteLine("Proxy started successfully. Press Ctrl+C to exit.");
        
            // Keep the application running
            await Task.Delay(-1);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex.Message}");
        }
    }
}
```

## API

| Member | Description |
| --- | --- |
| `TcpReverseProxy(int localPort, string remoteServerHost, int remoteServerPort)` | Creates a proxy for one target. |
| `Start()` | Starts listening. Throws `InvalidOperationException` if already started or the port cannot be opened. |
| `StopAsync()` | Stops listening, closes active connections and waits for them to finish. |
| `Stop()` | Blocking version of `StopAsync()`. Do not call it from a UI thread, because it can deadlock. |
| `IsRunning` | `true` while the proxy is started. |
| `CanRebind()` | Returns `true` if the local port is free to use. |

## Things to Know

- The proxy listens on all IPv4 interfaces (`0.0.0.0`) and has no authentication. Use a firewall if other machines must not connect.
- Each instance forwards to one target. There is no load balancing.
- Data is passed through unchanged: there is no TLS termination or HTTP header rewriting. With HTTP(S), clients send the proxy's address as the host name, so some servers reject the request or the certificate does not match.
- When either side closes its connection, the proxy closes both.
- Status and error messages are written to the console.

## Common Use Cases

- Forward local development traffic to a staging or remote server
- Relay connections to a service that clients cannot reach directly
- Testing network applications

## License

MIT

## Contributing

Contributions are welcome! Feel free to submit issues and pull requests.