namespace ScreenShare.Core.Playback;

// How many decoder restarts a session gets: at most `limit` inside any `window`.
public sealed class RestartBudget(int limit, TimeSpan window)
{
    private readonly Queue<TimeSpan> _restarts = new();

    // now = any monotonic clock. false = give up.
    public bool TrySpend(TimeSpan now)
    {
        while (_restarts.TryPeek(out var oldest) && now - oldest > window)
        {
            _restarts.Dequeue();
        }

        if (_restarts.Count >= limit)
        {
            return false;
        }

        _restarts.Enqueue(now);
        return true;
    }
}
