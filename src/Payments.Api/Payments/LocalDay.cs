namespace Payments.Api.Payments;

public static class LocalDay
{
    /// <summary>The calendar day it currently is in the account's own time zone.</summary>
    public static DateOnly For(DateTimeOffset utcNow, string timeZoneId)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
    }
}
