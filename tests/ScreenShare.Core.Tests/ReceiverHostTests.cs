using System.Net;
using System.Net.Sockets;
using ScreenShare.Core.Net;
using Xunit;

namespace ScreenShare.Core.Tests;

public class ReceiverHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FakeAdvertiser : IServiceAdvertiser
    {
        public List<(int Port, bool Encrypted)> Registered { get; } = [];

        public bool FailUnregister { get; set; }

        public Task RegisterAsync(int port, bool encrypted)
        {
            Registered.Add((port, encrypted));
            return Task.CompletedTask;
        }

        public Task UnregisterAsync() =>
            FailUnregister ? Task.FromException(new TimeoutException()) : Task.CompletedTask;
    }

    [Fact]
    public async Task Switch_RegistersTheListenerItStarted_EvenIfUnregisterFails()
    {
        using var certificate = TlsCertificate.CreateSelfSigned();
        var advertiser = new FakeAdvertiser();
        await using var host = new ReceiverHost(certificate, advertiser);

        await host.SwitchAsync(true);
        Assert.Equal((host.Port, true), advertiser.Registered[^1]);
        await host.SwitchAsync(true); // already there
        Assert.Single(advertiser.Registered);

        advertiser.FailUnregister = true;
        await host.SwitchAsync(false);

        Assert.False(host.Encrypted);
        Assert.Equal((host.Port, false), advertiser.Registered[^1]);
        Assert.True(host.CanSwitch);
    }

    [Fact]
    public async Task Server_DisposedRightAfterStart_DoesNotThrow()
    {
        using var certificate = TlsCertificate.CreateSelfSigned();
        for (var i = 0; i < 100; i++)
        {
            var server = new ReceiverServer(certificate);
            server.Start();
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Switch_IsRefusedDuringASession()
    {
        using var certificate = TlsCertificate.CreateSelfSigned();
        var advertiser = new FakeAdvertiser();
        await using var host = new ReceiverHost(certificate, advertiser);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.SessionStarted += session =>
        {
            session.Ended += _ => ended.TrySetResult();
            started.TrySetResult();
        };
        await host.SwitchAsync(false);

        using (var phone = new TcpClient())
        {
            await phone.ConnectAsync(IPAddress.Loopback, host.Port, Ct);
            await started.Task.WaitAsync(Ct);

            Assert.False(host.CanSwitch);
            await host.SwitchAsync(true);
            Assert.False(host.Encrypted);
            Assert.Single(advertiser.Registered);
        }

        await ended.Task.WaitAsync(Ct);
        Assert.True(host.CanSwitch);
    }
}
