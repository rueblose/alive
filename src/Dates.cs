using System;
using System.Globalization;

namespace AbletonManager
{
    /// <summary>
    /// Dates as a person says them: "Today", "Yesterday", "12 Dec", and with the year only when
    /// it is another one. 2026-12-12 in every row had to be read and compared with the calendar
    /// to learn that it is a fortnight ago. The exact date and time are a hover away — see Full.
    /// </summary>
    public static class Dates
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Short(DateTime utc)
        {
            if (utc == default(DateTime)) return "";
            DateTime t = utc.ToLocalTime(), today = DateTime.Today;
            if (t.Date == today) return "Today";
            if (t.Date == today.AddDays(-1)) return "Yesterday";
            return t.ToString(t.Year == today.Year ? "d MMM" : "d MMM yyyy", Inv);
        }

        /// <summary>The same with the time — where two of them on one day have to be told
        /// apart.</summary>
        public static string ShortWithTime(DateTime utc)
        {
            return utc == default(DateTime) ? "" : Short(utc) + ", " + utc.ToLocalTime().ToString("HH:mm", Inv);
        }

        /// <summary>Everything there is: for a hint.</summary>
        public static string Full(DateTime utc)
        {
            return utc == default(DateTime) ? "" : utc.ToLocalTime().ToString("dddd, d MMMM yyyy, HH:mm", Inv);
        }
    }
}
