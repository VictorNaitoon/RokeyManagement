namespace API.Services.Common
{
    /// <summary>
    /// Argentina calendar helpers. Argentina uses UTC-3 all year (no DST), so an
    /// Argentina calendar day runs from 03:00 UTC to 02:59:59.9999999 UTC of the next day.
    /// Date-only query params and calendar dates must be interpreted as Argentina days,
    /// never as UTC days: at 21:00 Argentina, UTC is already the next day.
    /// </summary>
    public static class ArgentinaTime
    {
        public static readonly TimeSpan UtcOffset = TimeSpan.FromHours(-3);

        /// <summary>
        /// UTC instant of 00:00 (Argentina) for the given calendar date.
        /// </summary>
        public static DateTime LocalDateToUtcStart(DateTime date)
        {
            var localMidnight = new DateTime(date.Year, date.Month, date.Day, 0, 0, 0, DateTimeKind.Unspecified);
            return DateTime.SpecifyKind(localMidnight - UtcOffset, DateTimeKind.Utc);
        }

        /// <summary>
        /// Last tick of the given Argentina calendar date (23:59:59.9999999 local), as a UTC instant.
        /// </summary>
        public static DateTime LocalDateToUtcEnd(DateTime date)
        {
            return LocalDateToUtcStart(date.AddDays(1)).AddTicks(-1);
        }

        /// <summary>
        /// Converts a UTC instant to the Argentina wall-clock time (Kind Unspecified).
        /// </summary>
        public static DateTime UtcToLocal(DateTime utc)
        {
            return DateTime.SpecifyKind(utc + UtcOffset, DateTimeKind.Unspecified);
        }

        /// <summary>
        /// Argentina calendar date (midnight, Kind Unspecified) for a stored UTC instant.
        /// </summary>
        public static DateTime UtcToLocalDate(DateTime utc)
        {
            return UtcToLocal(utc).Date;
        }

        /// <summary>
        /// Current Argentina calendar date (midnight, Kind Unspecified).
        /// </summary>
        public static DateTime Today(TimeProvider? timeProvider = null)
        {
            var ahora = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
            return UtcToLocalDate(ahora);
        }
    }
}
