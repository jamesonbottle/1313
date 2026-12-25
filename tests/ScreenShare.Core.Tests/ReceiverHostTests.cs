using ScreenShare.Core.Net;
using Xunit;

namespace ScreenShare.Core.Tests;

public class ReceiverHostTests
{
    private sealed class FakeAdvertiser : IServiceAdvertiser
    {
        public List<int> Registered { get; } = [];

        public bool FailUnregister { get; set; }

        public Task RegisterAsync(int port)
        {
            Registered.Add(port);
            return Task.CompletedTask;
        }

        public Task UnregisterAsync() =>
            FailUnregister ? Task.FromException(new TimeoutException()) : Task.CompletedTask;
    }

    [Fact]
    public async Task Advertise_RegistersTheListeningPort_AndDisposeClosesEvenIfUnregisterFails()
    {
        using var certificate = TlsCertificate.CreateSelfSigned();
        var advertiser = new FakeAdvertiser { FailUnregister = true };
        var host = new ReceiverHost(certificate, TestVideo.BothDecoders, advertiser);

        host.Listen();
        await host.AdvertiseAsync();
        Assert.NotEqual(0, host.Port);
        Assert.Equal([host.Port], advertiser.Registered);

        await host.DisposeAsync();
        Assert.Equal(0, host.Port);
    }

    [Fact]
    public async Task Server_DisposedRightAfterStart_DoesNotThrow()
    {
        using var certificate = TlsCertificate.CreateSelfSigned();
        for (var i = 0; i < 100; i++)
        {
            var server = new ReceiverServer(certificate, TestVideo.BothDecoders);
            server.Start();
            await server.DisposeAsync();
        }
    }
}
