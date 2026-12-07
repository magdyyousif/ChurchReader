namespace ChurchReader.Server.Calendar;

public sealed record CopticSeasonDefinition(
    string Id,
    string NameEn,
    string NameAr,
    string Category,
    string TypicalDates,
    string? SampleCopticDate,
    IReadOnlyList<string> ImpliedSeasons);

public sealed record AgriculturalPeriodDefinition(
    string Id,
    string NameEn,
    string NameAr,
    string CopticRange);

public static class CopticSeasonCatalog
{
    public static readonly IReadOnlyList<CopticSeasonDefinition> Seasons =
    [
        new("Annual", "Annual Season", "السنوي", "Annual", "Standard days outside feasts & fasts", "1741-02-15", []),
        new("Nairouz", "Feast of El-Nairouz (Coptic New Year)", "عيد النيروز", "Season", "1–16 Tout", "1741-01-01", []),
        new("FeastOfTheCross", "Feast of the Glorious Cross", "عيد الصليب المجيد", "MinorFeast", "17–19 Tout & 10 Baramhat", "1741-01-17", []),
        new("NativityFast", "Nativity Fast", "صوم الميلاد المجيد", "Fast", "16 Hatour – 28 Kiahk", "1741-03-20", []),
        new("Kiahk", "Month of Kiahk (Praises of St. Mary)", "شهر كيهك", "Season", "1–28 Kiahk", "1741-04-10", ["NativityFast"]),
        new("NativityParamoun", "Paramoun of the Nativity", "برمون الميلاد", "Fast", "28 Kiahk", "1741-04-28", ["NativityFast", "Kiahk"]),
        new("NativityFeast", "Feast of the Nativity", "عيد الميلاد المجيد", "MajorFeast", "29 Kiahk – 6 Touba", "1741-04-29", []),
        new("Circumcision", "Feast of the Circumcision", "عيد الختان المجيد", "MinorFeast", "6 Touba", "1741-05-06", ["NativityFeast"]),
        new("TheophanyParamoun", "Paramoun of the Theophany", "برمون الغطاس", "Fast", "10 Touba", "1741-05-10", []),
        new("Theophany", "Feast of the Theophany (Epiphany)", "عيد الغطاس المجيد", "MajorFeast", "11–12 Touba", "1741-05-11", []),
        new("WeddingOfCana", "Wedding at Cana of Galilee", "عرس قانا الجليل", "MinorFeast", "13 Touba", "1741-05-13", []),
        new("EntryIntoTemple", "Entry of the Lord into the Temple", "دخول السيد المسيح الهيكل", "MinorFeast", "8 Amsheer", "1741-06-08", []),
        new("NinevehFast", "Fast of Nineveh (Jonah's Fast)", "صوم يونان", "Fast", "Pascha −69 to −66", null, []),
        new("GreatLent", "Great Lent", "الصوم الكبير المقدس", "Fast", "Pascha −56 to −9", "1741-07-14", []),
        new("Annunciation", "Feast of the Annunciation", "عيد البشارة المجيد", "MajorFeast", "29 Baramhat", "1741-07-29", []),
        new("LazarusSaturday", "Lazarus Saturday", "سبت لعازر", "Season", "Pascha −8", null, []),
        new("PalmSunday", "Palm Sunday", "أحد الشعانين", "MajorFeast", "Pascha −7", null, []),
        new("HolyPascha", "Holy Pascha Week", "أسبوع الآلام المقدس", "Fast", "Pascha −6 to −1", null, []),
        new("Resurrection", "Feast of the Resurrection", "عيد القيامة المجيد", "MajorFeast", "Pascha Sunday", null, ["Holy50Days"]),
        new("ThomasSunday", "Thomas Sunday", "أحد توما", "MinorFeast", "Pascha +7", null, ["Holy50Days"]),
        new("Holy50Days", "Holy Fifty Days (Pentecostarion)", "الخماسين المقدسة", "Season", "Pascha to Pentecost (+49)", null, []),
        new("Ascension", "Feast of the Ascension", "عيد الصعود المجيد", "MajorFeast", "Pascha +39", null, ["Holy50Days"]),
        new("Pentecost", "Feast of Pentecost", "عيد العنصرة المجيد", "MajorFeast", "Pascha +49", null, ["Holy50Days"]),
        new("ApostlesFast", "Apostles' Fast", "صوم الرسل", "Fast", "Monday after Pentecost – 4 Abib", null, []),
        new("ApostlesFeast", "Feast of the Apostles (SS. Peter & Paul)", "عيد الرسل", "MinorFeast", "5 Abib", "1741-11-05", []),
        new("EntryIntoEgypt", "Entry of the Lord into Egypt", "دخول السيد المسيح أرض مصر", "MinorFeast", "24 Bashans", "1741-09-24", []),
        new("Transfiguration", "Feast of the Transfiguration", "عيد التجلي المجيد", "MinorFeast", "13 Mesra", "1741-12-13", ["StMaryFast"]),
        new("StMaryFast", "St. Mary's Fast", "صوم السيدة العذراء", "Fast", "1–15 Mesra", "1741-12-05", []),
        new("StMaryAssumption", "Assumption of St. Mary", "عيد صعود جسد السيدة العذراء", "MinorFeast", "16 Mesra", "1741-12-16", [])
    ];

    public static readonly IReadOnlyList<AgriculturalPeriodDefinition> AgriculturalPeriods =
    [
        new("WatersOfRivers", "Waters of the Rivers", "مياه الأنهار", "12 Baouna – 9 Babah"),
        new("SeedsAndHerbs", "Seeds, Herbs & Plants", "الزروع والعشب ونبات الحقل", "10 Babah – 10 Touba"),
        new("AirOfHeaven", "Air of Heaven & Fruits of the Earth", "أهوية السماء وثمرات الأرض", "11 Touba – 11 Baouna")
    ];

    private static readonly Dictionary<string, CopticSeasonDefinition> ByIdMap =
        Seasons.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

    public static CopticSeasonDefinition? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return ByIdMap.TryGetValue(id.Trim(), out var def) ? def : null;
    }

    public static bool IsValidSeasonId(string? id) => FindById(id) is not null;

    public static IReadOnlyList<string> ExpandOverrideSeasons(string seasonId)
    {
        var def = FindById(seasonId);
        if (def is null) return [seasonId];

        var list = new List<string> { def.Id };
        foreach (var implied in def.ImpliedSeasons)
        {
            if (!list.Contains(implied, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(implied);
            }
        }
        return list;
    }
}
