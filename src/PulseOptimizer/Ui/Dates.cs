namespace Pulse.Ui;

/// <summary>
/// "When" in plain words, counted in calendar days (the redesign fixes a bug here: something from Wednesday said
/// "yesterday" on Friday because it counted 24-hour periods). Today, yesterday, then "3 days ago" up to a week, then
/// the date.
/// </summary>
public static class Dates
{
    public static string Ago(DateTime when) => Ago(when, DateTime.Now);

    internal static string Ago(DateTime when, DateTime now)
    {
        int days = (now.Date - when.Date).Days;
        if (days <= 0)
        {
            var d = now - when;
            if (d.TotalMinutes < 2) return Loc.T("just now");
            if (d.TotalMinutes < 60) return Loc.F("{0} min ago", (int)d.TotalMinutes);
            return Loc.T("today");
        }
        if (days == 1) return Loc.T("yesterday");
        if (days < 7) return Loc.F("{0} days ago", days);
        return when.ToString(when.Year == now.Year ? "MMM d" : "MMM d, yyyy", System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>Minutes as "23 min" or "2h 17m".</summary>
    public static string Duration(double minutes) => minutes < 60 ? Loc.F("{0} min", (int)Math.Round(minutes)) : Loc.F("{0}h {1}m", (int)(minutes / 60), (int)Math.Round(minutes % 60));
}
