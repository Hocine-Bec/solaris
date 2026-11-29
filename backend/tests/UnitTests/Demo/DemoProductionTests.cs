using Domain.Common;
using Domain.Entities;
using FluentAssertions;
using Solaris.Demo;
using Solaris.Simulation;

namespace UnitTests.Demo;

// The demo systems' readings: the same device and day always give the same readings, so the seeder's history and
// the simulator's uploads agree.
public class DemoProductionTests
{
    private static readonly DemoDevice Phoenix = new(7, "unused", 8.2m, "AZ", UsTimeZones.Arizona, SystemCondition.Healthy,
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null);

    [Fact]
    public void Day_TheSameDeviceAndDay_GivesTheSameReadings()
    {
        var day = new DateOnly(2026, 6, 21);

        DemoProduction.Day(Phoenix, day).Should().Equal(DemoProduction.Day(Phoenix, day));
    }

    [Fact]
    public void Day_EverySlotOfTheLocalDay_DarkOnesZeroAndNoneAboveTheSystemsMost()
    {
        var day = new DateOnly(2026, 6, 21);
        var (fromUtc, toUtc) = LocalDays.WindowUtc(day, Phoenix.TimeZone);

        var readings = DemoProduction.Day(Phoenix, day);

        readings.Should().HaveCount((int)((toUtc - fromUtc) / EnergyReading.Slot));
        readings[0].SlotStart.Should().Be(fromUtc);
        readings[0].EnergyWh.Should().Be(0, "local midnight is dark");
        readings.Max(r => r.EnergyWh).Should().BeGreaterThan(0)
            .And.BeLessThanOrEqualTo((int)(EnergyReading.MaximumKwh(Phoenix.SystemSizeKw) * EnergyReading.WhPerKwh));
    }

    [Fact]
    public void Day_AFailingSystem_MakesLessThanAHealthyOneTheSameDay()
    {
        var day = new DateOnly(2026, 6, 21);
        var failing = Phoenix with { InstallationId = 8, Condition = SystemCondition.Failing };

        DemoProduction.Day(failing, day).Sum(r => r.EnergyWh).Should().BeLessThan(DemoProduction.Day(Phoenix, day).Sum(r => r.EnergyWh));
    }

    [Fact]
    public void Between_OnlySlotsThatStartAfterTheFirstAndEndByTheSecond()
    {
        var from = new DateTime(2026, 3, 1, 10, 7, 0, DateTimeKind.Utc);
        var until = new DateTime(2026, 3, 3, 9, 50, 0, DateTimeKind.Utc);

        var readings = DemoProduction.Between(Phoenix, from, until).ToList();

        readings[0].SlotStart.Should().Be(new DateTime(2026, 3, 1, 10, 15, 0, DateTimeKind.Utc));
        readings[^1].SlotStart.Should().Be(new DateTime(2026, 3, 3, 9, 30, 0, DateTimeKind.Utc));
        readings.Should().HaveCount((int)((readings[^1].SlotStart - readings[0].SlotStart) / EnergyReading.Slot) + 1, "no slot missing");
    }

    [Fact]
    public void Sun_NeighboursShareADaysWeather_AndARegionSometimesHasCloudsOfItsOwn()
    {
        var days = Enumerable.Range(0, 365).Select(n => new DateOnly(2026, 1, 1).AddDays(n)).ToList();

        // Arizona and Nevada share a region: the same sun every day
        days.Should().OnlyContain(d => DemoProduction.Sun("AZ", d) == DemoProduction.Sun("NV", d));
        // Texas and California don't: on some days one has clouds the other hasn't, though most days they move together
        days.Count(d => DemoProduction.Sun("TX", d) < DemoProduction.Sun("CA", d) * 0.85).Should().BeInRange(1, 60);
    }

    [Fact]
    public void RegionOf_EveryStateTheDemoUses_HasARegion_AndOneOutsideThemStaysTheSame()
    {
        Catalog.Cities.Should().OnlyContain(c => Catalog.RegionOf(c.State) < 100);
        // From its letters, so every process (the seeder, the simulator) gives it the same region
        Catalog.RegionOf("PR").Should().Be(100 + ('P' * 31 + 'R') % 100);
    }
}
