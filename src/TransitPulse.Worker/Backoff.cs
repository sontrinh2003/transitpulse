namespace TransitPulse.Worker;

/// <summary>Poll interval that doubles on each consecutive failure (up to 5 minutes) and resets on success.</summary>
public sealed class Backoff(TimeSpan interval)
{
    public static readonly TimeSpan Max = TimeSpan.FromMinutes(5);
    private readonly TimeSpan _interval = interval;
    private TimeSpan _current = interval;

    public TimeSpan Next(bool success)
    {
        if (success) _current = _interval;
        else
        {
            var doubled = _current * 2;
            _current = doubled > Max ? Max : doubled;
        }
        return _current;
    }
}
