using Domain.Common;
using Domain.Entities;
using Solaris.Simulation;

namespace Solaris.Demo;

/// <summary>
/// The energy a demo system makes in each quarter hour of one of its local days (BR-P4). The same device and day
/// always give the same readings, so the seeder's history and the simulator's uploads agree, and a reading sent twice
/// is the same reading. The weather is the country's for the day, as large weather systems move it, times its region's
/// (<see cref="Catalog.RegionOf"/>): neighbours see the same clouds. The country's part moves the fleet's middle and
/// everyone with it; a region's bad day, now and then, pulls its systems a little behind the rest (ADR 15).
/// </summary>
public static class DemoProduction
{
    /// <summary>The day's slots, from its local midnight, each with its energy in watt-hours (zero at night).</summary>
    public static IReadOnlyList<(DateTime SlotStart, int EnergyWh)> Day(DemoDevice device, DateOnly day)
    {
        var (fromUtc, toUtc) = LocalDays.WindowUtc(day, device.TimeZone);
        var slots = (int)((toUtc - fromUtc) / EnergyReading.Slot);

        var sun = Sun(device.State, day);
        var own = new Random(unchecked(device.InstallationId * 7_919 + day.DayNumber));
        var (low, high) = ProductionShape.Reaches(device.Condition);
        var reaches = low + (decimal)own.NextDouble() * (high - low);

        var dayKwh = Production.ExpectedKwh(device.SystemSizeKw, device.State, day.Month) * reaches * (decimal)sun;
        var weights = ProductionShape.SlotWeights(slots, ProductionShape.DaylightHours(day));
        var most = EnergyReading.MaximumKwh(device.SystemSizeKw);

        var readings = new List<(DateTime, int)>(slots);
        for (var slot = 0; slot < slots; slot++)
        {
            var kwh = weights[slot] <= 0 ? 0m : Math.Min(Math.Round(dayKwh * (decimal)weights[slot], 4), most);
            readings.Add((fromUtc + slot * EnergyReading.Slot, (int)Math.Round(kwh * EnergyReading.WhPerKwh)));
        }
        return readings;
    }

    /// <summary>
    /// The share of a clear day's sun a state had that day. The country's: seven days in ten clear or nearly, the rest
    /// cloudy, some heavily. Its region's, on top: most days the same as everyone's, about one in ten a few clouds of
    /// its own. The same state and day always give the same weather.
    /// </summary>
    public static double Sun(string state, DateOnly day)
    {
        var country = new Random(day.DayNumber);
        var everyone = country.NextDouble() < 0.7 ? 0.88 + country.NextDouble() * 0.12 : 0.5 + country.NextDouble() * 0.38;
        var region = new Random(unchecked(day.DayNumber * 397 + Catalog.RegionOf(state)));
        var local = region.NextDouble() < 0.9 ? 0.94 + region.NextDouble() * 0.06 : 0.7 + region.NextDouble() * 0.24;
        return everyone * local;
    }

    /// <summary>
    /// Every reading the device has made from <paramref name="fromUtc"/> up to <paramref name="untilUtc"/>: the slots
    /// that start at or after the first and end by the second.
    /// </summary>
    public static IEnumerable<(DateTime SlotStart, int EnergyWh)> Between(DemoDevice device, DateTime fromUtc, DateTime untilUtc)
    {
        var day = LocalDays.LocalDateOf(fromUtc, device.TimeZone);
        var lastDay = LocalDays.LocalDateOf(untilUtc, device.TimeZone);
        for (; day <= lastDay; day = day.AddDays(1))
            foreach (var reading in Day(device, day))
                if (reading.SlotStart >= fromUtc && reading.SlotStart + EnergyReading.Slot <= untilUtc)
                    yield return reading;
    }
}
