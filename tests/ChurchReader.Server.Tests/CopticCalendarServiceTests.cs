using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Calendar;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ChurchReader.Server.Tests;

public sealed class CopticCalendarServiceTests
{
    private readonly CopticCalendarService _cal = new();

    [Theory]
    [InlineData(2020, 4, 19)]
    [InlineData(2021, 5, 2)]
    [InlineData(2022, 4, 24)]
    [InlineData(2023, 4, 16)]
    [InlineData(2024, 5, 5)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 12)]
    [InlineData(2027, 5, 2)]
    [InlineData(2028, 4, 16)]
    [InlineData(2029, 4, 8)]
    [InlineData(2030, 4, 28)]
    [InlineData(2031, 4, 13)]
    [InlineData(2032, 5, 2)]
    [InlineData(2033, 4, 24)]
    [InlineData(2034, 4, 9)]
    [InlineData(2035, 4, 29)]
    public void GetOrthodoxPascha_MatchesVerifiedDates2020To2035(int year, int month, int day)
    {
        var actual = _cal.GetOrthodoxPascha(year);
        Assert.Equal(new DateOnly(year, month, day), actual);
        Assert.Equal(DayOfWeek.Sunday, actual.DayOfWeek);
    }

    [Theory]
    [InlineData(2023, 9, 10, 1739, 13, 5)]  // 5 Nasie 1739 (leap year)
    [InlineData(2023, 9, 11, 1739, 13, 6)]  // 6 Nasie 1739 (Coptic leap day!)
    [InlineData(2023, 9, 12, 1740, 1, 1)]   // 1 Tout 1740 (after Coptic leap year)
    [InlineData(2024, 9, 10, 1740, 13, 5)]  // 5 Nasie 1740 (common year)
    [InlineData(2024, 9, 11, 1741, 1, 1)]   // 1 Tout 1741
    [InlineData(2025, 1, 7, 1741, 4, 29)]   // 29 Kiahk 1741 (Nativity)
    [InlineData(2025, 1, 19, 1741, 5, 11)]  // 11 Touba 1741 (Theophany)
    [InlineData(2026, 9, 11, 1743, 1, 1)]   // 1 Tout 1743
    [InlineData(2027, 9, 11, 1743, 13, 6)]  // 6 Nasie 1743 (Coptic leap day!)
    [InlineData(2027, 9, 12, 1744, 1, 1)]   // 1 Tout 1744
    public void FromGregorianAndToGregorian_ExactConversionIncludingLeapYears(
        int gYear, int gMonth, int gDay, int cYear, int cMonth, int cDay)
    {
        var gregorian = new DateOnly(gYear, gMonth, gDay);
        var expectedCoptic = new CopticDate(cYear, cMonth, cDay);

        Assert.Equal(expectedCoptic, _cal.FromGregorian(gregorian));
        Assert.Equal(gregorian, _cal.ToGregorian(expectedCoptic));
    }

    [Fact]
    public void ConversionRoundTrip_IsLosslessAcrossTenYears()
    {
        var start = new DateOnly(2020, 1, 1);
        var end = new DateOnly(2030, 12, 31);

        for (var d = start; d <= end; d = d.AddDays(1))
        {
            var coptic = _cal.FromGregorian(d);
            var back = _cal.ToGregorian(coptic);
            Assert.Equal(d, back);
            Assert.InRange(coptic.Month, 1, 13);
            var maxDay = coptic.Month <= 12 ? 30 : (CopticCalendarService.IsCopticLeapYear(coptic.Year) ? 6 : 5);
            Assert.InRange(coptic.Day, 1, maxDay);
        }
    }

    [Theory]
    [InlineData(2, 9, "WatersOfRivers")]
    [InlineData(2, 10, "SeedsAndHerbs")]
    [InlineData(5, 10, "SeedsAndHerbs")]
    [InlineData(5, 11, "AirOfHeaven")]
    [InlineData(10, 11, "AirOfHeaven")]
    [InlineData(10, 12, "WatersOfRivers")]
    [InlineData(1, 1, "WatersOfRivers")]
    [InlineData(13, 5, "WatersOfRivers")]
    public void AgriculturalPeriod_MatchesExactCopticDateBoundaries(int month, int day, string expected)
    {
        Assert.Equal(expected, CopticCalendarService.GetAgriculturalPeriod(month, day));
    }

    [Fact]
    public void TwentyNinthCommemoration_ExcludesToubaAndAmsheer()
    {
        Assert.True(_cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 1, 29)).Is29thCommemoration);
        Assert.True(_cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 7, 29)).Is29thCommemoration);
        Assert.False(_cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 5, 29)).Is29thCommemoration); // Touba
        Assert.False(_cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 6, 29)).Is29thCommemoration); // Amsheer
    }

    [Fact]
    public void TuneAndVespersShift_SaturdayVespersBecomesSundayAdam()
    {
        // Saturday, Oct 25, 2025 -> 15 Babah 1742 (Watos)
        var sat = new DateOnly(2025, 10, 25);
        Assert.Equal(DayOfWeek.Saturday, sat.DayOfWeek);

        var satDay = _cal.GetLiturgicalDay(sat, useVespersNextDay: false);
        Assert.Equal("Watos", satDay.Tune);
        Assert.Equal(new CopticDate(1742, 2, 15), satDay.CopticDate);

        var satVespers = _cal.GetLiturgicalDay(sat, useVespersNextDay: true);
        Assert.Equal("Adam", satVespers.Tune);
        Assert.Equal(DayOfWeek.Sunday, satVespers.DayOfWeek);
        Assert.Equal(new CopticDate(1742, 2, 16), satVespers.CopticDate);
    }

    [Fact]
    public void MovableSeasons_AccuratelyTrackPascha2025()
    {
        // Orthodox Pascha 2025 = April 20, 2025
        var pascha = new DateOnly(2025, 4, 20);

        Assert.Contains("NinevehFast", _cal.GetLiturgicalDay(pascha.AddDays(-69)).ActiveSeasons);
        Assert.Contains("GreatLent", _cal.GetLiturgicalDay(pascha.AddDays(-55)).ActiveSeasons);
        Assert.Equal("Prodigal Son Sunday", _cal.GetLiturgicalDay(pascha.AddDays(-35)).SpecialDayName);
        Assert.Equal("LazarusSaturday", _cal.GetLiturgicalDay(pascha.AddDays(-8)).PrimarySeason);
        Assert.Equal("PalmSunday", _cal.GetLiturgicalDay(pascha.AddDays(-7)).PrimarySeason);
        Assert.Equal("Good Friday", _cal.GetLiturgicalDay(pascha.AddDays(-2)).SpecialDayName);
        Assert.Equal("Resurrection", _cal.GetLiturgicalDay(pascha).PrimarySeason);
        Assert.Equal("Thomas Sunday", _cal.GetLiturgicalDay(pascha.AddDays(7)).SpecialDayName);
        Assert.Equal("Ascension", _cal.GetLiturgicalDay(pascha.AddDays(39)).PrimarySeason);
        Assert.Equal("Pentecost", _cal.GetLiturgicalDay(pascha.AddDays(49)).PrimarySeason);
        Assert.Contains("ApostlesFast", _cal.GetLiturgicalDay(pascha.AddDays(50)).ActiveSeasons);
    }

    [Fact]
    public async Task CalendarHttpEndpoint_ReturnsLiturgicalDayForCopticOverride()
    {
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();

        var resp = await client.GetAsync("/api/calendar/day?copticDate=1741-04-29");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("29 Kiahk 1741", json.GetProperty("copticDate").GetProperty("formattedEn").GetString());
        Assert.Equal("NativityFeast", json.GetProperty("primarySeason").GetString());
        Assert.Equal("SeedsAndHerbs", json.GetProperty("agriculturalPeriod").GetString());
        Assert.Equal("Tuesday", json.GetProperty("dayOfWeek").GetString());

        // Verify Dec 13, 2026 = 4 Kiahk 1743 (Sunday, Adam, Kiahk) and DayOfWeek serializes as string
        var resp2 = await client.GetAsync("/api/calendar/day?date=2026-12-13");
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        var json2 = await resp2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("4 Kiahk 1743", json2.GetProperty("copticDate").GetProperty("formattedEn").GetString());
        Assert.Equal("Sunday", json2.GetProperty("dayOfWeek").GetString());
        Assert.Equal("Adam", json2.GetProperty("tune").GetString());
        Assert.Equal("Kiahk", json2.GetProperty("primarySeason").GetString());
    }
}
