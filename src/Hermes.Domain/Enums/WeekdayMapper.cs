
namespace Hermes.Domain.Enums;

/// <summary>
/// Converts the weekday of a date to <see cref="Weekdays"/>.
/// </summary>
public static class WeekdayMapper
{
    public static Weekdays ToHermesWeekday(DateTime localWallClock) =>
      localWallClock.DayOfWeek switch
      {
          DayOfWeek.Monday => Weekdays.Monday,
          DayOfWeek.Tuesday => Weekdays.Tuesday,
          DayOfWeek.Wednesday => Weekdays.Wednesday,
          DayOfWeek.Thursday => Weekdays.Thursday,
          DayOfWeek.Friday => Weekdays.Friday,
          DayOfWeek.Saturday => Weekdays.Saturday,
          DayOfWeek.Sunday => Weekdays.Sunday,
          _ => Weekdays.Monday
      };
}
