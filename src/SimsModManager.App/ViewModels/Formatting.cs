namespace SimsModManager.App.ViewModels;

/// <summary>
/// Display strings shared by ViewModels. Pure functions, so they're tested directly. The culture is a parameter
/// (callers pass <c>CultureInfo.CurrentCulture</c>) so tests get the same output on every machine.
/// </summary>
public static class Formatting
{
    private static readonly string[] SizeUnits = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>1536 → "1.5 KB". Binary units (1 KB = 1024 B), like Windows Explorer.</summary>
    public static string FileSize(long bytes, IFormatProvider culture)
    {
        double value = bytes;
        var unit = 0;
        while (Math.Abs(value) >= 1024 && unit < SizeUnits.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        // Whole bytes have no decimals; larger units get one, which is what people can compare at a glance.
        var format = unit == 0 ? "0" : "0.#";
        return value.ToString(format, culture) + " " + SizeUnits[unit];
    }

    /// <summary>"today 18:03", "yesterday 09:15", or the short date and time for anything older.</summary>
    public static string When(DateTime utc, DateTimeOffset now, TimeZoneInfo zone, IFormatProvider culture)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var time = local.ToString("t", culture);

        if (local.Date == today)
        {
            return "today " + time;
        }

        return local.Date == today.AddDays(-1)
            ? "yesterday " + time
            : local.ToString("d", culture) + " " + time;
    }
}
