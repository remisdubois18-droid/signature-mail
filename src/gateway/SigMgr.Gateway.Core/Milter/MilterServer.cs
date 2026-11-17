using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Gateway.Milter;

/// <summary>Serveur milter TCP : une session par connexion du MTA.</summary>
public sealed class MilterServer : IAsyncDisposable
{
    private readonly TcpListener listener;
    private readonly IMessageProcessor processor;
    private readonly MilterOptions options;
    private readonly Action<GatewayEvent> log;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<Task, byte> sessions = new();
    private Task? acceptLoop;

    public MilterServer(IPEndPoint endpoint, IMessageProcessor processor, MilterOptions options, Action<GatewayEvent> log)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        listener = new TcpListener(endpoint);
        this.processor = processor ?? throw new ArgumentNullException(nameof(processor));
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public IPEndPoint LocalEndpoint => (IPEndPoint)listener.LocalEndpoint;

    public void Start()
    {
        listener.Start();
        acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync().ConfigureAwait(false);
        listener.Stop();
        if (acceptLoop is not null)
        {
            await acceptLoop.ConfigureAwait(false);
        }

        await Task.WhenAll(sessions.Keys.ToArray()).ConfigureAwait(false);
        stopping.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stopping.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            client.NoDelay = true;
            Task session = Task.Run(async () =>
            {
                using (client)
                {
                    await using NetworkStream stream = client.GetStream();
                    using var milterSession = new MilterSession(stream, processor, options, log);
                    await milterSession.RunAsync(stopping.Token).ConfigureAwait(false);
                }
            });
            sessions.TryAdd(session, 0);
            _ = session.ContinueWith(t => sessions.TryRemove(t, out _), TaskScheduler.Default);
        }
    }
}
