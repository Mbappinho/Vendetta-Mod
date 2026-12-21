using System;
using Vendetta.Core.Bridge;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// Turns the game's date and time into the mod's calendar: one mod day is gameMinutesPerSimDay minutes of
/// game time (balance.json), counted from 1 January 1900 of the game's calendar. Loading an older save makes
/// the clock go back; the host then keeps the mod's calendar from going backwards.
/// </summary>
/// <remarks>
/// The epoch was 2020 until the first games in GTA 6: the calendar stayed at day 0, so the game's year comes
/// before 2020. A year before 1900 is not trusted as a date: the session count takes over.
/// </remarks>
public sealed class ClockReader
{
    private static readonly DateTime Epoch = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly int _gameMinutesPerDay;
    private bool _monthFromOne;
    private bool _hasValidDate;
    private int _lastValidDay;
    private int _lastMinuteOfDay = -1;
    private long _sessionMinutes;

    public ClockReader(int gameMinutesPerSimDay)
    {
        _gameMinutesPerDay = Math.Max(1, gameMinutesPerSimDay);
    }

    /// <summary>True when the game gives no date: the calendar then starts at 0 with each game session.</summary>
    public bool SessionOnly { get; private set; }

    /// <summary>The game's clock as read, for the log: "game date 2026-05-12 23:20" or the session count.</summary>
    public static string Describe(WorldSnapshot s) =>
        s.Has(PlayerFlags.HasDate) && s.Year > 0
            ? "game date " + s.Year.ToString("0000", System.Globalization.CultureInfo.InvariantCulture) + "-" + s.Month + "-" + s.DayOfMonth
                + " " + s.Hour.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ":" + s.Minute.ToString("00", System.Globalization.CultureInfo.InvariantCulture)
                + (s.Year < Epoch.Year ? " (year too early: minutes counted since launch)" : string.Empty)
            : "no date (minutes counted since launch), " + s.Hour.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ":" + s.Minute.ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    public GameClock Read(WorldSnapshot snapshot)
    {
        if (snapshot == null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        int minuteOfDay = Math.Max(0, Math.Min(1439, snapshot.MinuteOfDay));
        long minutes;
        if (snapshot.Has(PlayerFlags.HasDate) && snapshot.Year >= Epoch.Year && snapshot.Year <= 9999)
        {
            SessionOnly = false;
            minutes = (DaysSinceEpoch(snapshot.Year, snapshot.Month, snapshot.DayOfMonth) * 1440L) + minuteOfDay;
            _hasValidDate = true;
            _lastValidDay = (int)Math.Max(0, Math.Min(int.MaxValue, minutes / _gameMinutesPerDay));
            return new GameClock(_lastValidDay, minuteOfDay, snapshot.RealMilliseconds);
        }
        else if (_hasValidDate)
        {
            // Hold the last valid calendar day across a transient snapshot without a date.
            SessionOnly = false;
            return new GameClock(_lastValidDay, minuteOfDay, snapshot.RealMilliseconds);
        }
        else
        {
            SessionOnly = true;
            if (_lastMinuteOfDay >= 0)
            {
                int delta = (minuteOfDay - _lastMinuteOfDay + 1440) % 1440;
                // More than half a day forward in one read is the clock going back (a checkpoint): not counted.
                if (delta <= 720)
                {
                    _sessionMinutes += delta;
                }
            }

            _lastMinuteOfDay = minuteOfDay;
            minutes = _sessionMinutes;
        }

        int day = (int)Math.Max(0, Math.Min(int.MaxValue, minutes / _gameMinutesPerDay));
        return new GameClock(day, minuteOfDay, snapshot.RealMilliseconds);
    }

    private long DaysSinceEpoch(int year, int month, int dayOfMonth)
    {
        // The game counts months from 0, like GTA V and RDR 2; a 12 means it counts from 1.
        if (month >= 12)
        {
            _monthFromOne = true;
        }

        int monthIndex = _monthFromOne ? month - 1 : month;
        monthIndex = Math.Max(0, Math.Min(11, monthIndex));
        int safeYear = Math.Max(1, Math.Min(9999, year));
        DateTime date = new DateTime(safeYear, monthIndex + 1, 1, 0, 0, 0, DateTimeKind.Utc)
            .AddDays(Math.Max(1, Math.Min(31, dayOfMonth)) - 1);
        return (long)Math.Floor((date - Epoch).TotalDays);
    }
}
