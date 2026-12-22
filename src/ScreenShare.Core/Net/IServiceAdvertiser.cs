namespace ScreenShare.Core.Net;

// Publishes the listener on the network. ReceiverHost never overlaps calls.
public interface IServiceAdvertiser
{
    // Replaces any earlier registration.
    Task RegisterAsync(int port, bool encrypted);

    Task UnregisterAsync();
}
