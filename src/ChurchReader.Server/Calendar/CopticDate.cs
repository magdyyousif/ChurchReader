using System.Text.Json.Serialization;

namespace ChurchReader.Server.Calendar;

public readonly record struct CopticDate(int Year, int Month, int Day) : IComparable<CopticDate>
{
    public static readonly (string En, string Ar, string Cop)[] Months =
    [
        ("Tout",      "توت",      "Ⲑⲱⲟⲩⲧ"),
        ("Babah",     "بابة",     "Ⲡⲁⲟⲡⲓ"),
        ("Hatour",    "هاتور",    "Ⲁⲑⲱⲣ"),
        ("Kiahk",     "كيهك",     "Ⲭⲟⲓⲁⲕ"),
        ("Touba",     "طوبة",     "Ⲧⲱⲃⲓ"),
        ("Amsheer",   "أمشير",    "Ⲙⲉϣⲓⲣ"),
        ("Baramhat",  "برمهات",   "Ⲡⲁⲣⲉⲙϩⲁⲧ"),
        ("Baramouda", "برمودة",   "Ⲫⲁⲣⲙⲟⲩⲑⲓ"),
        ("Bashans",   "بشنس",     "Ⲡⲁϣⲟⲛⲥ"),
        ("Baouna",    "بؤونة",    "Ⲡⲁⲱⲛⲓ"),
        ("Abib",      "أبيب",     "Ⲉⲡⲏⲡ"),
        ("Mesra",     "مسرى",     "Ⲙⲉⲥⲱⲣⲏ"),
        ("Nasie",     "النسيء",   "Ⲡⲓⲕⲟⲩϫⲓ ⲛ̀ⲁ̀ⲃⲟⲧ")
    ];

    public string MonthNameEn => Month is >= 1 and <= 13 ? Months[Month - 1].En : "Unknown";
    public string MonthNameAr => Month is >= 1 and <= 13 ? Months[Month - 1].Ar : "";
    public string MonthNameCop => Month is >= 1 and <= 13 ? Months[Month - 1].Cop : "";

    public string MmDd => $"{Month:D2}-{Day:D2}";
    public string IsoKey => $"{Year:D4}-{Month:D2}-{Day:D2}";
    public string FormattedEn => $"{Day} {MonthNameEn} {Year}";
    public string FormattedAr => $"{Day} {MonthNameAr} {Year}";

    public int CompareTo(CopticDate other)
    {
        var cmp = Year.CompareTo(other.Year);
        if (cmp != 0) return cmp;
        cmp = Month.CompareTo(other.Month);
        return cmp != 0 ? cmp : Day.CompareTo(other.Day);
    }

    public static bool TryParseIso(string? value, out CopticDate result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Trim().Split('-');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var y) ||
            !int.TryParse(parts[1], out var m) ||
            !int.TryParse(parts[2], out var d))
        {
            return false;
        }

        if (y < 1 || m is < 1 or > 13)
        {
            return false;
        }

        var maxDay = m <= 12 ? 30 : (CopticCalendarService.IsCopticLeapYear(y) ? 6 : 5);
        if (d < 1 || d > maxDay)
        {
            return false;
        }

        result = new CopticDate(y, m, d);
        return true;
    }
}

public sealed record LiturgicalDayInfo(
    DateOnly GregorianDate,
    DateOnly EffectiveGregorianDate,
    bool UseVespersNextDay,
    CopticDate CopticDate,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] DayOfWeek DayOfWeek,
    string Tune,
    string AgriculturalPeriod,
    bool Is29thCommemoration,
    DateOnly PaschaDate,
    int PaschaOffset,
    string PrimarySeason,
    IReadOnlyList<string> ActiveSeasons,
    string? SpecialDayName);
