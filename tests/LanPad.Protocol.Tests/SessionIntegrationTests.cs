using System.Collections.Concurrent;
using System.Net;
using LanPad.Protocol.Client;
using LanPad.Protocol.Messages;
using LanPad.Protocol.Security;
using LanPad.Protocol.Server;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class SessionIntegrationTests
{
    [TestMethod]
    public async Task Emparejar_con_pin_y_reconectar_con_el_secreto_guardado()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var sink = new FakeInputSink();
        var store = new InMemoryDeviceStore();
        await using var server = CreateServer(sink, store);
        await server.StartAsync(cts.Token);

        string? savedSecret = null;
        var prompts = 0;
        await using var client = new RemoteClient(new RemoteClientOptions
        {
            DeviceId = "dev-1",
            DeviceName = "Pixel 8",
            PinProvider = prompt =>
            {
                prompts++;
                return Task.FromResult<string?>(prompts == 1 ? WrongPin(server.Pairing.Current!.Pin) : server.Pairing.Current!.Pin);
            },
            SecretAcquired = (secret, _, _) =>
            {
                savedSecret = secret;
                return Task.CompletedTask;
            }
        });

        var info = await client.ConnectAsync(IPAddress.Loopback, server.Port, "PC-Test", null, cts.Token);

        Assert.IsTrue(info.PairingCompleted);
        Assert.AreEqual("PC-Test", info.HostName);
        Assert.AreEqual(2, prompts, "El primer PIN debe fallar y el segundo acertar.");
        Assert.IsNotNull(savedSecret);
        Assert.AreEqual(32, Convert.FromBase64String(savedSecret).Length);
        Assert.AreEqual(1, (await store.ListAsync(cts.Token)).Count);

        await client.SendAsync(new PointerMoveMessage(10.5, -4, false), cts.Token);
        await client.SendAsync(new PointerButtonMessage("left", true), cts.Token);
        await client.SendAsync(new PointerButtonMessage("left", false), cts.Token);
        await client.SendAsync(new TextMessage("pingüino"), cts.Token);

        await sink.WaitForAsync("move:10.5:-4", cts.Token);
        await sink.WaitForAsync("button:left:True", cts.Token);
        await sink.WaitForAsync("text:pingüino", cts.Token);

        await client.DisconnectAsync();
        await WaitUntilAsync(() => server.Status.ActiveDeviceId is null, cts.Token);
        Assert.IsTrue(sink.ReleaseAllCount >= 1, "Al cerrar la sesión se deben liberar las entradas.");

        await using var reconnected = new RemoteClient(new RemoteClientOptions
        {
            DeviceId = "dev-1",
            DeviceName = "Pixel 8"
        });
        var second = await reconnected.ConnectAsync(
            IPAddress.Loopback,
            server.Port,
            "PC-Test",
            Convert.FromBase64String(savedSecret),
            cts.Token);

        Assert.IsFalse(second.PairingCompleted);
        Assert.AreEqual(1, (await store.ListAsync(cts.Token)).Count, "Guardar de nuevo no debe duplicar el dispositivo.");

        await reconnected.SendAsync(new PointerMoveMessage(1, 2, false), cts.Token);
        await sink.WaitForAsync("move:1:2", cts.Token);
        await reconnected.DisconnectAsync();
    }

    [TestMethod]
    public async Task El_servidor_cierra_la_sesion_si_no_llega_trafico_en_el_plazo()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var sink = new FakeInputSink();
        var store = new InMemoryDeviceStore();
        await using var server = CreateServer(sink, store, idle: TimeSpan.FromSeconds(1), heartbeat: TimeSpan.FromMilliseconds(250));
        await server.StartAsync(cts.Token);

        await using var client = await ConnectPairedAsync(server, cts.Token, new RemoteClientOptions
        {
            DeviceId = "dev-idle",
            DeviceName = "Pixel",
            RespondToServerPings = false,
            SendHeartbeat = false
        });

        await WaitUntilAsync(() => server.Status.ActiveDeviceId is null, cts.Token);
        Assert.IsTrue(sink.ReleaseAllCount >= 1);
        Assert.IsNotNull(server.Status.LastError);
        StringAssert.Contains(server.Status.LastError!, "Sin tráfico");
    }

    [TestMethod]
    public async Task La_latencia_p95_en_loopback_es_menor_de_30_ms()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var sink = new FakeInputSink();
        var store = new InMemoryDeviceStore();
        await using var server = CreateServer(sink, store);
        await server.StartAsync(cts.Token);

        await using var client = await ConnectPairedAsync(server, cts.Token, new RemoteClientOptions
        {
            DeviceId = "dev-lat",
            DeviceName = "Pixel",
            SendHeartbeat = false
        });

        var samples = new List<double>();
        for (var i = 0; i < 50; i++)
        {
            samples.Add(await client.PingAsync(cts.Token));
        }

        samples.Sort();
        var p95 = samples[(int)Math.Ceiling(0.95 * samples.Count) - 1];
        Assert.IsTrue(p95 < 30, $"El p95 fue {p95:0.00} ms, por encima de 30 ms.");
        Console.WriteLine($"Loopback p95: {p95:0.00} ms");
    }

    [TestMethod]
    public async Task Una_segunda_sesion_recibe_busy_mientras_la_primera_sigue()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var store = new InMemoryDeviceStore();
        await using var server = CreateServer(new FakeInputSink(), store);
        await server.StartAsync(cts.Token);

        await using var first = await ConnectPairedAsync(server, cts.Token, new RemoteClientOptions
        {
            DeviceId = "dev-busy-1",
            DeviceName = "Pixel 1"
        });
        await using var second = new RemoteClient(new RemoteClientOptions
        {
            DeviceId = "dev-busy-2",
            DeviceName = "Pixel 2"
        });

        var error = await Assert.ThrowsExactlyAsync<RemoteClientException>(() =>
            second.ConnectAsync(IPAddress.Loopback, server.Port, "PC-Test", null, cts.Token));
        Assert.AreEqual("busy", error.Code);
        StringAssert.Contains(error.Message, "sesión de control activa");
        await first.DisconnectAsync();
    }

    [TestMethod]
    public async Task Envios_concurrentes_mantienen_el_canal_seguro()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var sink = new FakeInputSink();
        var store = new InMemoryDeviceStore();
        await using var server = CreateServer(sink, store, heartbeat: TimeSpan.FromMilliseconds(50));
        await server.StartAsync(cts.Token);

        await using var client = await ConnectPairedAsync(server, cts.Token, new RemoteClientOptions
        {
            DeviceId = "dev-concurrent",
            DeviceName = "Pixel"
        });

        var sends = Enumerable.Range(0, 80)
            .Select(i => client.SendAsync(new PointerMoveMessage(i + 1, -(i + 1), false), cts.Token))
            .ToArray();
        await Task.WhenAll(sends);

        for (var i = 1; i <= 80; i++)
        {
            await sink.WaitForAsync($"move:{i}:-{i}", cts.Token);
        }

        Assert.IsNotNull(server.Status.ActiveDeviceId, "La sesión no debe cerrarse por contadores fuera de orden.");
        await client.DisconnectAsync();
    }

    private static RemoteControlServer CreateServer(
        FakeInputSink sink,
        InMemoryDeviceStore store,
        TimeSpan? idle = null,
        TimeSpan? heartbeat = null)
        => new(
            new RemoteControlServerOptions
            {
                HostName = "PC-Test",
                Identity = HostIdentity.CreateNew(),
                Port = 0,
                IdleTimeout = idle ?? TimeSpan.FromSeconds(5),
                HeartbeatInterval = heartbeat ?? TimeSpan.FromSeconds(1)
            },
            store,
            sink);

    private static async Task<RemoteClient> ConnectPairedAsync(
        RemoteControlServer server,
        CancellationToken cancellationToken,
        RemoteClientOptions options)
    {
        var client = new RemoteClient(options with
        {
            PinProvider = _ => Task.FromResult<string?>(server.Pairing.Current!.Pin)
        });
        await client.ConnectAsync(IPAddress.Loopback, server.Port, "PC-Test", null, cancellationToken);
        return client;
    }

    private static string WrongPin(string pin) => pin == "000000" ? "000001" : "000000";

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private sealed class InMemoryDeviceStore : IPairedDeviceStore
    {
        private readonly ConcurrentDictionary<string, PairedDevice> _devices = new(StringComparer.Ordinal);

        public Task<PairedDevice?> FindAsync(string deviceId, CancellationToken cancellationToken)
            => Task.FromResult(_devices.TryGetValue(deviceId, out var device) ? device : null);

        public Task SaveAsync(PairedDevice device, CancellationToken cancellationToken)
        {
            _devices[device.DeviceId] = device;
            return Task.CompletedTask;
        }

        public Task RevokeAsync(string deviceId, CancellationToken cancellationToken)
        {
            _devices.TryRemove(deviceId, out _);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<PairedDevice>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<PairedDevice>>(_devices.Values.ToArray());
    }

    private sealed class FakeInputSink : IInputSink
    {
        private readonly ConcurrentQueue<string> _events = new();
        private readonly SemaphoreSlim _signal = new(0);
        private int _releaseCount;

        public int ReleaseAllCount => Volatile.Read(ref _releaseCount);

        public void MoveRelative(double dx, double dy) => Add($"move:{dx}:{dy}");
        public void MoveAbsolute(double x, double y) => Add($"abs:{x}:{y}");
        public void Button(string button, bool down) => Add($"button:{button}:{down}");
        public void Scroll(double dx, double dy) => Add($"scroll:{dx}:{dy}");
        public void Key(int vk, bool down, int modifiers) => Add($"key:{vk}:{down}:{modifiers}");

        public void Text(string text) => Add($"text:{text}");
        public void Media(string action) => Add($"media:{action}");
        public void App(string action, string? id) => Add($"app:{action}:{id}");
        public void ClipboardText(string text) => Add($"clipboard:{text}");
        public void Power(string action) => Add($"power:{action}");

        public void ReleaseAll()
        {
            Interlocked.Increment(ref _releaseCount);
            Add("release");
        }

        public async Task WaitForAsync(string expected, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (_events.Any(e => e == expected))
                {
                    return;
                }

                await _signal.WaitAsync(TimeSpan.FromMilliseconds(100), cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        private void Add(string value)
        {
            _events.Enqueue(value);
            _signal.Release();
        }
    }
}

