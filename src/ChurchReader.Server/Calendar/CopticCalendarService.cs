namespace ChurchReader.Server.Calendar;

public sealed class CopticCalendarService
{
    // Julian Day Number of 1 Tout 1 AM (29 August 284 AD Julian)
    private const int CopticEpochJdn = 1825030;

    public static bool IsCopticLeapYear(int copticYear) => (copticYear + 1) % 4 == 0;

    public CopticDate FromGregorian(DateOnly gregorianDate)
    {
        var jdn = GregorianToJdn(gregorianDate.Year, gregorianDate.Month, gregorianDate.Day);
        return FromJdn(jdn);
    }

    public DateOnly ToGregorian(CopticDate copticDate)
    {
        var jdn = ToJdn(copticDate);
        return JdnToGregorian(jdn);
    }

    /// <summary>
    /// Computes Orthodox / Alexandrian Pascha (Easter Sunday) in the Gregorian calendar
    /// using the Meeus Julian algorithm converted via Julian Day Number.
    /// </summary>
    public DateOnly GetOrthodoxPascha(int gregorianYear)
    {
        var a = gregorianYear % 4;
        var b = gregorianYear % 7;
        var c = gregorianYear % 19;
        var d = (19 * c + 15) % 30;
        var e = (2 * a + 4 * b - d + 34) % 7;
        var julianMonth = (d + e + 114) / 31; // 3 = March, 4 = April
        var julianDay = ((d + e + 114) % 31) + 1;

        var jdn = JulianToJdn(gregorianYear, julianMonth, julianDay);
        return JdnToGregorian(jdn);
    }

    public LiturgicalDayInfo GetLiturgicalDay(DateOnly gregorianDate, bool useVespersNextDay = false)
    {
        var effective = useVespersNextDay ? gregorianDate.AddDays(1) : gregorianDate;
        var coptic = FromGregorian(effective);
        var dow = effective.DayOfWeek;

        // Adam: Sun, Mon, Tue; Watos: Wed, Thu, Fri, Sat
        var tune = dow is DayOfWeek.Sunday or DayOfWeek.Monday or DayOfWeek.Tuesday
            ? "Adam"
            : "Watos";

        var agriPeriod = GetAgriculturalPeriod(coptic.Month, coptic.Day);
        var is29th = coptic.Day == 29 && coptic.Month != 5 && coptic.Month != 6;

        // Compute nearest relevant Pascha (current Gregorian year)
        var pascha = GetOrthodoxPascha(effective.Year);
        var paschaOffset = effective.DayNumber - pascha.DayNumber;

        var seasons = new List<string>();
        string? specialDay = null;

        // 1. Movable Pascha-based seasons & feasts
        if (paschaOffset is >= -69 and <= -66)
        {
            seasons.Add("NinevehFast");
            if (paschaOffset == -66) specialDay = "Jonah's Passover";
        }
        else if (paschaOffset is >= -55 and <= -9)
        {
            seasons.Add("GreatLent");
            specialDay = paschaOffset switch
            {
                -56 => "Preparation Sunday",
                -49 => "Treasures Sunday",
                -42 => "Temptation Sunday",
                -35 => "Prodigal Son Sunday",
                -28 => "Samaritan Woman Sunday",
                -21 => "Paralysed Man Sunday",
                -14 => "Man Born Blind Sunday",
                -9  => "Last Friday of Great Lent",
                _ => null
            };
        }
        else if (paschaOffset == -56)
        {
            seasons.Add("GreatLent");
            specialDay = "Preparation Sunday";
        }
        else if (paschaOffset == -8)
        {
            seasons.Add("LazarusSaturday");
            specialDay = "Lazarus Saturday";
        }
        else if (paschaOffset == -7)
        {
            seasons.Add("PalmSunday");
            specialDay = "Palm Sunday";
        }
        else if (paschaOffset is >= -6 and <= -1)
        {
            seasons.Add("HolyPascha");
            specialDay = paschaOffset switch
            {
                -3 => "Maundy Thursday",
                -2 => "Good Friday",
                -1 => "Bright Saturday",
                _ => "Holy Pascha Week"
            };
        }
        else if (paschaOffset == 0)
        {
            seasons.Add("Resurrection");
            seasons.Add("Holy50Days");
            specialDay = "Feast of the Resurrection";
        }
        else if (paschaOffset is >= 1 and <= 49)
        {
            seasons.Add("Holy50Days");
            if (paschaOffset == 7)
            {
                seasons.Add("ThomasSunday");
                specialDay = "Thomas Sunday";
            }
            if (paschaOffset == 39)
            {
                seasons.Add("Ascension");
                specialDay = "Feast of the Ascension";
            }
            if (paschaOffset == 49)
            {
                seasons.Add("Pentecost");
                specialDay = "Feast of Pentecost";
            }
        }

        // Apostles' Fast: Monday after Pentecost (+50) through 4 Abib of Pascha's Coptic year (Feast of Apostles is 5 Abib)
        var paschaCopticYear = FromGregorian(pascha).Year;
        var apostlesFeastGregorian = ToGregorian(new CopticDate(paschaCopticYear, 11, 5));
        if (paschaOffset >= 50 && effective < apostlesFeastGregorian)
        {
            seasons.Add("ApostlesFast");
        }
        else if (coptic.Month == 11 && coptic.Day == 5)
        {
            seasons.Add("ApostlesFeast");
            specialDay ??= "Feast of the Apostles";
        }

        // 2. Fixed Coptic calendar feasts & fasts
        if (IsInCopticRange(coptic.Month, coptic.Day, 1, 1, 1, 16))
        {
            seasons.Add("Nairouz");
            if (coptic.Day == 1) specialDay ??= "Feast of El-Nairouz (Coptic New Year)";
        }

        if ((coptic.Month == 1 && coptic.Day is >= 17 and <= 19) || (coptic.Month == 7 && coptic.Day == 10))
        {
            seasons.Add("FeastOfTheCross");
            specialDay ??= "Feast of the Glorious Cross";
        }

        if (IsInCopticRange(coptic.Month, coptic.Day, 3, 16, 4, 28))
        {
            seasons.Add("NativityFast");
            if (coptic.Month == 4) seasons.Add("Kiahk");
            if (coptic.Month == 4 && coptic.Day == 28)
            {
                seasons.Add("NativityParamoun");
                specialDay ??= "Paramoun of the Nativity";
            }
        }

        if (IsInCopticRange(coptic.Month, coptic.Day, 4, 28, 5, 6))
        {
            seasons.Add("NativityFeast");
            if (coptic.Month == 4 && coptic.Day == 29) specialDay ??= "Feast of the Nativity";
            if (coptic.Month == 5 && coptic.Day == 6)
            {
                seasons.Add("Circumcision");
                specialDay ??= "Feast of the Circumcision";
            }
        }

        if (coptic.Month == 5 && coptic.Day is >= 10 and <= 12)
        {
            seasons.Add("Theophany");
            if (coptic.Day == 10)
            {
                seasons.Add("TheophanyParamoun");
                specialDay ??= "Paramoun of the Theophany";
            }
            if (coptic.Day == 11) specialDay ??= "Feast of the Theophany (Epiphany)";
        }

        if (coptic.Month == 5 && coptic.Day == 13)
        {
            seasons.Add("WeddingOfCana");
            specialDay ??= "Wedding at Cana of Galilee";
        }

        if (coptic.Month == 6 && coptic.Day == 8)
        {
            seasons.Add("EntryIntoTemple");
            specialDay ??= "Entry of the Lord into the Temple";
        }

        if (coptic.Month == 7 && coptic.Day == 29)
        {
            seasons.Add("Annunciation");
            specialDay ??= "Feast of the Annunciation";
        }

        if (coptic.Month == 9 && coptic.Day == 24)
        {
            seasons.Add("EntryIntoEgypt");
            specialDay ??= "Entry of the Lord into Egypt";
        }

        if (coptic.Month == 12 && coptic.Day is >= 1 and <= 15)
        {
            seasons.Add("StMaryFast");
            if (coptic.Day == 13)
            {
                seasons.Add("Transfiguration");
                specialDay ??= "Feast of the Transfiguration";
            }
        }
        else if (coptic.Month == 12 && coptic.Day == 16)
        {
            seasons.Add("StMaryAssumption");
            specialDay ??= "Feast of the Assumption of St. Mary";
        }

        if (seasons.Count == 0)
        {
            seasons.Add("Annual");
        }

        // Primary season: prefer high-precedence feast/fast over background seasons
        var primarySeason = SelectPrimarySeason(seasons);

        return new LiturgicalDayInfo(
            GregorianDate: gregorianDate,
            EffectiveGregorianDate: effective,
            UseVespersNextDay: useVespersNextDay,
            CopticDate: coptic,
            DayOfWeek: dow,
            Tune: tune,
            AgriculturalPeriod: agriPeriod,
            Is29thCommemoration: is29th,
            PaschaDate: pascha,
            PaschaOffset: paschaOffset,
            PrimarySeason: primarySeason,
            ActiveSeasons: seasons,
            SpecialDayName: specialDay);
    }

    public LiturgicalDayInfo GetLiturgicalDayForCopticDate(CopticDate copticDate)
    {
        var gregorian = ToGregorian(copticDate);
        return GetLiturgicalDay(gregorian, useVespersNextDay: false);
    }

    public LiturgicalDayInfo ApplySeasonOverride(LiturgicalDayInfo day, string? seasonOverride)
    {
        if (string.IsNullOrWhiteSpace(seasonOverride))
        {
            return day;
        }

        var def = CopticSeasonCatalog.FindById(seasonOverride);
        if (def is null)
        {
            return day;
        }

        var expanded = CopticSeasonCatalog.ExpandOverrideSeasons(def.Id);
        return day with
        {
            PrimarySeason = def.Id,
            ActiveSeasons = expanded,
            SpecialDayName = def.Id == "Annual" ? null : def.NameEn
        };
    }

    public LiturgicalDayInfo ApplyDayOfWeekOverride(LiturgicalDayInfo day, string? dayOfWeekOverride)
    {
        if (string.IsNullOrWhiteSpace(dayOfWeekOverride))
        {
            return day;
        }

        if (!Enum.TryParse<DayOfWeek>(dayOfWeekOverride.Trim(), ignoreCase: true, out var dow))
        {
            return day;
        }

        var tune = dow is DayOfWeek.Sunday or DayOfWeek.Monday or DayOfWeek.Tuesday
            ? "Adam"
            : "Watos";

        return day with
        {
            DayOfWeek = dow,
            Tune = tune
        };
    }

    public static string GetAgriculturalPeriod(int month, int day)
    {
        // 10 Babah (02-10) – 10 Touba (05-10): Seeds and Herbs
        if (IsInCopticRange(month, day, 2, 10, 5, 10))
        {
            return "SeedsAndHerbs";
        }

        // 11 Touba (05-11) – 11 Baouna (10-11): Air of Heaven
        if (IsInCopticRange(month, day, 5, 11, 10, 11))
        {
            return "AirOfHeaven";
        }

        // 12 Baouna (10-12) – 9 Babah (02-09): Waters of the Rivers
        return "WatersOfRivers";
    }

    public static bool IsInCopticRange(int month, int day, int fromMonth, int fromDay, int toMonth, int toDay)
    {
        var current = month * 100 + day;
        var start = fromMonth * 100 + fromDay;
        var end = toMonth * 100 + toDay;

        return start <= end
            ? current >= start && current <= end
            : current >= start || current <= end; // wraps across Coptic New Year (Nasie -> Tout)
    }

    private static string SelectPrimarySeason(List<string> seasons)
    {
        string[] precedence =
        [
            "Resurrection", "HolyPascha", "PalmSunday", "LazarusSaturday",
            "Pentecost", "Ascension", "ThomasSunday", "Annunciation",
            "NativityFeast", "Theophany", "NativityParamoun", "TheophanyParamoun",
            "Circumcision", "WeddingOfCana", "EntryIntoTemple", "EntryIntoEgypt", "Transfiguration",
            "FeastOfTheCross", "Holy50Days", "GreatLent", "NinevehFast",
            "StMaryAssumption", "ApostlesFeast", "Nairouz",
            "Kiahk", "NativityFast", "StMaryFast", "ApostlesFast", "Annual"
        ];

        foreach (var p in precedence)
        {
            if (seasons.Contains(p))
            {
                return p;
            }
        }
        return seasons[0];
    }

    private static CopticDate FromJdn(int jdn)
    {
        var r = jdn - CopticEpochJdn;
        var year = (int)Math.Floor((4.0 * r + 1463.0) / 1461.0);
        var yearStart = 365 * (year - 1) + (year / 4);
        var dayOfYear = r - yearStart;
        var month = (dayOfYear / 30) + 1;
        var day = (dayOfYear % 30) + 1;
        return new CopticDate(year, month, day);
    }

    private static int ToJdn(CopticDate date)
    {
        var yearStart = 365 * (date.Year - 1) + (date.Year / 4);
        return CopticEpochJdn + yearStart + 30 * (date.Month - 1) + (date.Day - 1);
    }

    private static int GregorianToJdn(int year, int month, int day)
    {
        var a = (14 - month) / 12;
        var y = year + 4800 - a;
        var m = month + 12 * a - 3;
        return day + (153 * m + 2) / 5 + 365 * y + y / 4 - y / 100 + y / 400 - 32045;
    }

    private static int JulianToJdn(int year, int month, int day)
    {
        var a = (14 - month) / 12;
        var y = year + 4800 - a;
        var m = month + 12 * a - 3;
        return day + (153 * m + 2) / 5 + 365 * y + y / 4 - 32083;
    }

    private static DateOnly JdnToGregorian(int jdn)
    {
        var a = jdn + 32044;
        var b = (4 * a + 3) / 146097;
        var c = a - (146097 * b) / 4;
        var d = (4 * c + 3) / 1461;
        var e = c - (1461 * d) / 4;
        var m = (5 * e + 2) / 153;

        var day = e - (153 * m + 2) / 5 + 1;
        var month = m + 3 - 12 * (m / 10);
        var year = 100 * b + d - 4800 + (m / 10);
        return new DateOnly(year, month, day);
    }
}
