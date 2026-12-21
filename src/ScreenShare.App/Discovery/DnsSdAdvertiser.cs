using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.NetworkManagement.Dns;

namespace ScreenShare.App.Discovery;

// Advertises the receiver as _screenshare._tcp through the Windows DNS-SD API.
// Calls must not overlap: register, unregister and dispose from one place.
public sealed class DnsSdAdvertiser : IAsyncDisposable
{
    private const string ServiceType = "_screenshare._tcp.local";
    private const uint RequestPending = 9506; // DNS_REQUEST_PENDING
    private const uint QueryRequestVersion1 = 1;
    private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(10);

    private Registration? _registration;

    // PC name as it appears in the phone's list (one DNS label).
    public static string InstanceName { get; } = ToLabel(Dns.GetHostName());

    // Replaces any earlier registration. `encrypted` becomes TXT tls=1 or tls=0.
    public async Task RegisterAsync(int port, bool encrypted)
    {
        await UnregisterAsync().ConfigureAwait(false);

        var registration = new Registration();
        var completion = registration.Start(checked((ushort)port), encrypted);
        var status = await completion.WaitAsync(CompletionTimeout).ConfigureAwait(false);
        if (status != 0)
        {
            registration.Free();
            throw new Win32Exception((int)status, "DNS-SD registration failed.");
        }

        _registration = registration;
    }

    public async Task UnregisterAsync()
    {
        var registration = _registration;
        if (registration is null)
        {
            return;
        }

        _registration = null;

        // On timeout the memory is left allocated: Windows may still call back into it.
        await registration.Stop().WaitAsync(CompletionTimeout).ConfigureAwait(false);
        registration.Free();
    }

    public async ValueTask DisposeAsync() => await UnregisterAsync().ConfigureAwait(false);

    private static string ToLabel(string hostName)
    {
        var label = hostName.Split('.')[0];
        return label.Length > 63 ? label[..63] : label;
    }

    // The native memory of one registration; it must stay valid until deregistration completes.
    private sealed unsafe class Registration
    {
        private DNS_SERVICE_REGISTER_REQUEST* _request;
        private DNS_SERVICE_INSTANCE* _instance;
        private GCHandle _self;
        private TaskCompletionSource<uint> _completion = NewCompletion();

        public Task<uint> Start(ushort port, bool encrypted)
        {
            var key = "tls";
            var value = encrypted ? "1" : "0";
            fixed (char* serviceName = $"{InstanceName}.{ServiceType}")
            fixed (char* hostName = $"{InstanceName}.local")
            fixed (char* keyPointer = key)
            fixed (char* valuePointer = value)
            {
                var keys = stackalloc Windows.Win32.Foundation.PCWSTR[] { keyPointer };
                var values = stackalloc Windows.Win32.Foundation.PCWSTR[] { valuePointer };

                // Copies every string, so nothing has to stay pinned afterwards.
                _instance = PInvoke.DnsServiceConstructInstance(
                    serviceName, hostName, null, null, port, 0, 0, 1, keys, values);
            }

            if (_instance is null)
            {
                throw new InvalidOperationException("DnsServiceConstructInstance failed.");
            }

            _self = GCHandle.Alloc(this);
            _request = (DNS_SERVICE_REGISTER_REQUEST*)NativeMemory.AllocZeroed((nuint)sizeof(DNS_SERVICE_REGISTER_REQUEST));
            _request->Version = QueryRequestVersion1;
            _request->pServiceInstance = _instance;
            _request->pRegisterCompletionCallback = &OnComplete;
            _request->pQueryContext = (void*)GCHandle.ToIntPtr(_self);

            var status = PInvoke.DnsServiceRegister(_request, null);
            if (status != RequestPending)
            {
                Free();
                throw new Win32Exception((int)status, "DnsServiceRegister failed.");
            }

            return _completion.Task;
        }

        public Task<uint> Stop()
        {
            _completion = NewCompletion();
            var status = PInvoke.DnsServiceDeRegister(_request, null);
            if (status != RequestPending)
            {
                _completion.TrySetResult(status);
            }

            return _completion.Task;
        }

        public void Free()
        {
            if (_self.IsAllocated)
            {
                _self.Free();
            }

            if (_request is not null)
            {
                NativeMemory.Free(_request);
                _request = null;
            }

            if (_instance is not null)
            {
                PInvoke.DnsServiceFreeInstance(_instance);
                _instance = null;
            }
        }

        private static TaskCompletionSource<uint> NewCompletion() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static void OnComplete(uint status, void* context, DNS_SERVICE_INSTANCE* instance)
        {
            // The callback owns the instance it is given.
            if (instance is not null)
            {
                PInvoke.DnsServiceFreeInstance(instance);
            }

            var registration = (Registration)GCHandle.FromIntPtr((nint)context).Target!;
            registration._completion.TrySetResult(status);
        }
    }
}
