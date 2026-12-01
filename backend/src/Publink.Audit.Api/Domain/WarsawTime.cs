namespace Publink.Audit.Api.Domain;

public static class WarsawTime
{
    public const string TimeZoneName = "Europe/Warsaw";

    private static readonly TimeZoneInfo Tz = ResolveTimeZone();

    private static TimeZoneInfo ResolveTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Central European Standard Time");
        }
    }

    public static DateTimeOffset Now => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Tz);

    public static DateTimeOffset ToPolishTime(DateTime utcDateTime)
    {
        var utc = utcDateTime.Kind == DateTimeKind.Utc
            ? utcDateTime
            : DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);
        var offset = Tz.GetUtcOffset(utc);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToOffset(offset);
    }

    /// <summary>
    /// Converts inclusive Polish calendar dates [from, to] into UTC range [fromUtc, toExclusiveUtc).
    /// Handles CET/CEST transitions (23h and 25h days) safely without throwing on invalid/ambiguous times.
    /// </summary>
    public static (DateTime? FromUtc, DateTime? ToExclusiveUtc) GetUtcRange(DateOnly? from, DateOnly? to)
    {
        DateTime? fromUtc = from.HasValue ? LocalMidnightToUtc(from.Value) : null;
        DateTime? toExclusiveUtc = to.HasValue ? LocalMidnightToUtc(to.Value.AddDays(1)) : null;
        return (fromUtc, toExclusiveUtc);
    }

    private static DateTime LocalMidnightToUtc(DateOnly date)
    {
        // Midnight in Europe/Warsaw is never an invalid or ambiguous DST transition hour (DST shifts happen at 02:00/03:00).
        var localMidnight = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, Tz);
    }
}
