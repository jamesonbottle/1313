namespace ScreenShare.Core.Net;

// Raised by ReceiverSession when a phone wants to connect. The UI shows PhoneName and Code,
// then calls Allow or Deny. Decision is cancelled if the phone leaves first.
public sealed class ConsentRequest
{
    private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConsentRequest(string phoneName, string? code)
    {
        PhoneName = phoneName;
        Code = code;
    }

    public string PhoneName { get; }

    // 6-digit pairing code; null means an unencrypted link, which has none.
    public string? Code { get; }

    public Task<bool> Decision => _decision.Task;

    public void Allow() => _decision.TrySetResult(true);

    public void Deny() => _decision.TrySetResult(false);

    internal void Cancel() => _decision.TrySetCanceled();
}
