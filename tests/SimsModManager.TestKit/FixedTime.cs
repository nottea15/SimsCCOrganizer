namespace SimsModManager.TestKit;

/// <summary>A clock stopped at one moment, in UTC: for tests whose results include a time (names, "date added").</summary>
public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
