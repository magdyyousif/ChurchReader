using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Data.Seed;

public sealed class SampleLibrarySeeder(
    BookImportExportService importExport,
    LiveStateRepository liveStateRepository)
{
    public static LibraryBackupDto CreateSampleLibrary()
    {
        var euchologion = new BookPackageDto(
            SchemaVersion: BookImportExportService.CurrentSchemaVersion,
            Book: new BookDto(
                Id: "euchologion",
                TitleEn: "The Holy Euchologion",
                TitleAr: "الخولاجي المقدس",
                TitleCop: "Ⲡⲓⲉⲩⲭⲟⲗⲟⲅⲓⲟⲛ ⲉⲑⲟⲩⲁⲃ",
                BookType: "Liturgical",
                CanonicalOrder: 10,
                DefaultColumns: ["en", "cop", "ar"]),
            Sections:
            [
                // Service 1: Vespers & Matins Incense
                new SectionPackageDto(
                    Id: "svc-vespers",
                    ParentSectionId: null,
                    TitleEn: "Vespers & Matins Incense",
                    TitleAr: "رفع بخور عشية وباكر",
                    TitleCop: "Ⲡⲓϣⲟⲩⲣⲏ ⲛ̀ⲧⲉ ϩⲁⲛⲁⲣⲟⲩϩⲓ ⲛⲉⲙ ϩⲁⲛⲁⲧⲟⲟⲩⲓ̀",
                    CanonicalOrder: 10,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "1-110",
                    Chunks: []),

                new SectionPackageDto(
                    Id: "sec-thanksgiving",
                    ParentSectionId: "svc-vespers",
                    TitleEn: "Prayer of Thanksgiving",
                    TitleAr: "صلاة الشكر",
                    TitleCop: "Ⲡⲓϣⲉⲡϩⲙⲟⲧ",
                    CanonicalOrder: 10,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: true,
                    SourcePageRange: "1-4",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-thanks-01",
                            CanonicalOrder: 10,
                            Label: "Opening of Thanksgiving",
                            SpeakerRole: "P",
                            IsInaudible: false,
                            IsSeasonal: false,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock("rubric", En: "The priest begins the Prayer of Thanksgiving aloud:", Ar: "يبدأ الكاهن صلاة الشكر جهراً:"),
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "P",
                                    En: "Let us give thanks to the beneficent and merciful God, the Father of our Lord, God, and Savior Jesus Christ.",
                                    Cop: "Ⲙⲁⲣⲉⲛϣⲉⲡϩⲙⲟⲧ ⲛ̀ⲧⲟⲧϥ ⲙ̀ⲡⲓⲣⲉϥⲉⲣⲡⲉⲑⲛⲁⲛⲉϥ ⲟⲩⲟϩ ⲛ̀ⲛⲁⲏⲧ Ⲫϯ Ⲫⲓⲱⲧ ⲙ̀Ⲡⲉⲛϭⲟⲓⲥ ⲟⲩⲟϩ Ⲡⲉⲛⲛⲟⲩϯ ⲟⲩⲟϩ Ⲡⲉⲛⲥⲱⲧⲏⲣ Ⲓⲏⲥⲟⲩⲥ Ⲡⲓⲭ̀ⲣⲓⲥⲧⲟⲥ.",
                                    Ar: "فلنشكر صانع الخيرات الرحوم الله أبا ربنا وإلهنا ومخلصنا يسوع المسيح.")
                            ]),
                        new ChunkPackageDto(
                            Id: "euch-thanks-02",
                            CanonicalOrder: 20,
                            Label: "Deacon Response & Saved Us",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "D",
                                    En: "Pray.",
                                    Cop: "Ϣ̀ⲗⲏⲗ.",
                                    Ar: "صلوا."),
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "C",
                                    En: "Lord have mercy. Save us and have mercy on us, for Thou {{ChristAction}} and saved us.",
                                    Cop: "Ⲕⲩⲣⲓⲉ ⲉ̀ⲗⲉⲏ̀ⲥⲟⲛ. Ⲥⲱϯ ⲙ̀ⲙⲟⲛ ⲟⲩⲟϩ ⲛⲁⲓ ⲛⲁⲛ ϫⲉ {{ChristAction}} ⲁⲕⲥⲱϯ ⲙ̀ⲙⲟⲛ.",
                                    Ar: "يا رب ارحم. خلصنا وارحمنا لأنك {{ChristAction}} وخلصتنا.")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-incense-silent",
                    ParentSectionId: "svc-vespers",
                    TitleEn: "Prayer of Incense (Silent)",
                    TitleAr: "أوشية البخور (سراً)",
                    TitleCop: "Ⲧⲉⲩⲭⲏ ⲙ̀ⲡⲓⲥ̀ⲑⲟⲓⲛⲟⲩϥⲓ",
                    CanonicalOrder: 20,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "5",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-incense-01",
                            CanonicalOrder: 10,
                            Label: "Inaudible Priest Prayer",
                            SpeakerRole: "P",
                            IsInaudible: true,
                            IsSeasonal: false,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock("rubric", En: "The priest prays silently while placing incense:", Ar: "يصلي الكاهن سراً أثناء وضع البخور:"),
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "P",
                                    IsInaudible: true,
                                    En: "O God the Great, the Eternal, without beginning and without end, great in His counsel and mighty in His works.",
                                    Cop: "Ⲫϯ ⲡⲓⲛⲓϣϯ ⲡⲓϣⲁ ⲉ̀ⲛⲉϩ ⲡⲓⲁⲧⲁⲣⲭⲏ ⲟⲩⲟϩ ⲛ̀ⲁⲧⲭⲱⲕ ⲡⲓⲛⲓϣϯ ϧⲉⲛ ⲡⲉϥⲥⲟϭⲛⲓ.",
                                    Ar: "يا الله العظيم الأبدي الذي بلا بداية ولا نهاية، العظيم في مشورته والقادر في أعماله.")
                            ])
                    ]),

                // Seasonal Slot: Gospel Response (Annual, Nativity, Great Lent)
                new SectionPackageDto(
                    Id: "sec-gospel-annual",
                    ParentSectionId: "svc-vespers",
                    TitleEn: "Gospel Response (Annual)",
                    TitleAr: "مرد الإنجيل (سنوي)",
                    TitleCop: "Ⲡⲓⲉⲣⲟⲩⲱ̀ ⲙ̀ⲡⲓⲉⲩⲁⲅⲅⲉⲗⲓⲟⲛ",
                    CanonicalOrder: 30,
                    SlotKey: "vespers.gospel-response",
                    LiturgicalRuleJson: "{\"matchMode\":\"any\",\"rules\":[{\"seasons\":[\"Annual\"]}],\"priority\":10}",
                    IsPinnedQuickJump: false,
                    SourcePageRange: "54",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-gospel-annual-01",
                            CanonicalOrder: 10,
                            Label: "Annual Gospel Response",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "C",
                                    En: "Blessed is He who comes in the name of the Lord; our Lord, God, Savior, and King of us all, Jesus Christ.",
                                    Cop: "Ϥ̀ⲥ̀ⲙⲁⲣⲱⲟⲩⲧ ⲛ̀ϫⲉ ⲫⲏⲉ̀ⲑⲛⲏⲟⲩ ϧⲉⲛ ⲫ̀ⲣⲁⲛ ⲙ̀Ⲡϭ̅ⲥ̅.",
                                    Ar: "مبارك الآتي باسم الرب ربنا وإلهنا ومخلصنا وملكنا كلنا يسوع المسيح.")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-gospel-nativity",
                    ParentSectionId: "svc-vespers",
                    TitleEn: "Gospel Response (Nativity)",
                    TitleAr: "مرد الإنجيل (عيد الميلاد)",
                    TitleCop: "Ⲡⲓⲉⲣⲟⲩⲱ̀ ⲛ̀ⲧⲉ ⲡⲓϫⲓⲛⲙⲓⲥⲓ",
                    CanonicalOrder: 30,
                    SlotKey: "vespers.gospel-response",
                    LiturgicalRuleJson: "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"04-28\",\"to\":\"05-06\"}}],\"priority\":90}",
                    IsPinnedQuickJump: false,
                    SourcePageRange: "55",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-gospel-nativity-01",
                            CanonicalOrder: 10,
                            Label: "Nativity Gospel Response",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "C",
                                    En: "Today Christ is born in Bethlehem of Judea according to the prophetic sayings.",
                                    Cop: "Ⲙ̀ⲫⲟⲟⲩ ⲁⲩⲙⲓⲥⲓ ⲙ̀Ⲡⲓⲭ̀ⲣⲓⲥⲧⲟⲥ ϧⲉⲛ Ⲃⲏⲑⲗⲉⲉ̀ⲙ ⲛ̀ⲧⲉ ϯⲒⲟⲩⲇⲉⲁ.",
                                    Ar: "اليوم ولد المسيح في بيت لحم اليهودية كالأقوال النبوية.")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-gospel-lent",
                    ParentSectionId: "svc-vespers",
                    TitleEn: "Gospel Response (Great Lent)",
                    TitleAr: "مرد الإنجيل (الصوم الكبير)",
                    TitleCop: "Ⲡⲓⲉⲣⲟⲩⲱ̀ ⲛ̀ⲧⲉ ϯⲛⲏⲥⲧⲓⲁ",
                    CanonicalOrder: 30,
                    SlotKey: "vespers.gospel-response",
                    LiturgicalRuleJson: "{\"matchMode\":\"any\",\"rules\":[{\"seasons\":[\"GreatLent\"]}],\"priority\":70}",
                    IsPinnedQuickJump: false,
                    SourcePageRange: "56",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-gospel-lent-01",
                            CanonicalOrder: 10,
                            Label: "Great Lent Gospel Response",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "C",
                                    En: "If we fast from evil and keep His commandments, we shall behold His glory.",
                                    Cop: "Ⲉ̀ϣⲱⲡ ⲁⲛϣⲁⲛⲉⲣⲛⲏⲥⲧⲉⲩⲓⲛ ⲉ̀ⲃⲟⲗ ϩⲁ ⲛⲓⲡⲉⲧϩⲱⲟⲩ.",
                                    Ar: "إن صمنا عن الشرور وحفظنا وصاياه نعاين مجده.")
                            ])
                    ]),

                // Service 2: Liturgy of St. Basil
                new SectionPackageDto(
                    Id: "svc-basil",
                    ParentSectionId: null,
                    TitleEn: "Liturgy of Saint Basil",
                    TitleAr: "قداس القديس باسيليوس",
                    TitleCop: "Ϯⲁ̀ⲛⲁⲫⲟⲣⲁ ⲛ̀ⲧⲉ ⲡⲓⲁ̀ⲅⲓⲟⲥ Ⲃⲁⲥⲓⲗⲓⲟⲥ",
                    CanonicalOrder: 20,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "140-310",
                    Chunks: []),

                new SectionPackageDto(
                    Id: "sec-reconciliation",
                    ParentSectionId: "svc-basil",
                    TitleEn: "Litany of the Fathers & Clergy",
                    TitleAr: "أوشية الآباء",
                    TitleCop: "Ϯⲉⲩⲭⲏ ⲛ̀ⲧⲉ ⲛⲓⲓⲟϯ",
                    CanonicalOrder: 10,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "242",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-basil-fathers-01",
                            CanonicalOrder: 10,
                            Label: "Commemoration of Pope & Bishop",
                            SpeakerRole: "P",
                            IsInaudible: false,
                            IsSeasonal: false,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: "sec-psalm-150",
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "P",
                                    En: "Keep in safety our honored father the patriarch {{PopeName}} and his partner in the apostolic ministry {{BishopName}}.",
                                    Cop: "Ⲁ̀ⲣⲉϩ ⲉ̀ⲡⲉⲛⲓⲱⲧ ⲉⲧⲧⲁⲓⲏⲟⲩⲧ ⲛ̀ⲁⲣⲭⲏⲉ̀ⲣⲉⲩⲥ {{PopeName}} ⲛⲉⲙ {{BishopName}}.",
                                    Ar: "احفظ لنا أبانا المكرم رئيس الكهنة {{PopeName}} وشريكه في الخدمة الرسولية {{BishopName}}."),
                                new ChunkBlock(
                                    Type: "cross_ref",
                                    En: "During Communion, see Psalm 150 (p. 290).",
                                    Ar: "أثناء التناول انظر المزمور ١٥٠ (ص ٢٩٠).",
                                    CrossRefSectionId: "sec-psalm-150")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-seasons",
                    ParentSectionId: "svc-basil",
                    TitleEn: "Litany of the Seasons (Waters / Seeds / Air)",
                    TitleAr: "أوشية المياه والزروع والأهوية",
                    TitleCop: "Ϯⲉⲩⲭⲏ ⲛ̀ⲧⲉ ⲛⲓⲙⲱⲟⲩ",
                    CanonicalOrder: 20,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "249",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-basil-seasons-01",
                            CanonicalOrder: 10,
                            Label: "Seasonal Agricultural Blessing",
                            SpeakerRole: "P",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "P",
                                    En: "Graciously accord, O Lord, to {{SeasonalBlessing}} this year; bless them.",
                                    Cop: "Ⲁ̀ⲣⲓⲭⲁⲣⲓⲍⲉⲥⲑⲉ Ⲡϭ̅ⲥ̅ {{SeasonalBlessing}} ϧⲉⲛ ⲧⲁⲓⲣⲟⲙⲡⲓ ⲑⲁⲓ ⲥ̀ⲙⲟⲩ ⲉ̀ⲣⲱⲟⲩ.",
                                    Ar: "تفضل يا رب {{SeasonalBlessing}} في هذه السنة باركها.")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-psalm-150",
                    ParentSectionId: "svc-basil",
                    TitleEn: "Psalm 150 (Distribution)",
                    TitleAr: "المزمور ١٥٠ (التوزيع)",
                    TitleCop: "Ⲯⲁⲗⲙⲟⲥ ⲣ̅ⲛ̅",
                    CanonicalOrder: 30,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: true,
                    SourcePageRange: "290",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-psalm150-01",
                            CanonicalOrder: 10,
                            Label: "Praise God in All His Saints",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: false,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "refrain",
                                    Speaker: "C",
                                    En: "Alleluia. Praise God in all His saints. Alleluia. Praise Him in the firmament of His power. Alleluia.",
                                    Cop: "Ⲁⲗⲗⲏⲗⲟⲩⲓⲁ. Ⲥ̀ⲙⲟⲩ ⲉ̀Ⲫϯ ϧⲉⲛ ⲛⲏⲉⲑⲟⲩⲁⲃ ⲧⲏⲣⲟⲩ ⲛ̀ⲧⲁϥ. Ⲁⲗⲗⲏⲗⲟⲩⲓⲁ.",
                                    Ar: "هلليلويا. سبحوا الله في جميع قديسيه. هلليلويا. سبحوه في جلد قوته. هلليلويا.")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-communion-hymn",
                    ParentSectionId: "svc-basil",
                    TitleEn: "O Listen O People of Christ (2-Col En/Ar)",
                    TitleAr: "اسمعوا يا شعب المسيح",
                    TitleCop: null,
                    CanonicalOrder: 40,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "302",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-comm-hymn-01",
                            CanonicalOrder: 10,
                            Label: "Verse 1",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: false,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "C",
                                    En: "O listen, O people of Christ, to the voice of the Shepherd calling you to His holy table.",
                                    Ar: "اسمعوا يا شعب المسيح صوت الراعي يدعوكم إلى مائدته المقدسة.")
                            ])
                    ]),

                new SectionPackageDto(
                    Id: "sec-lenten-short",
                    ParentSectionId: "svc-basil",
                    TitleEn: "Preparation Sunday Short Hymn (1-Col En)",
                    TitleAr: null,
                    TitleCop: null,
                    CanonicalOrder: 50,
                    SlotKey: null,
                    LiturgicalRuleJson: "{\"matchMode\":\"any\",\"rules\":[{\"seasons\":[\"GreatLent\"]}],\"priority\":60}",
                    IsPinnedQuickJump: false,
                    SourcePageRange: "306",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-lent-short-01",
                            CanonicalOrder: 10,
                            Label: "Short English Hymn",
                            SpeakerRole: "C",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "C",
                                    En: "Prepare your hearts with fasting and prayer, for the kingdom of heaven is at hand.")
                            ])
                    ]),

                // Service 3: Back-of-Book Blessings (2-Col Cop/Ar)
                new SectionPackageDto(
                    Id: "svc-blessings",
                    ParentSectionId: null,
                    TitleEn: "Other Prayers & Blessings",
                    TitleAr: "صلوات وبركات أخرى",
                    TitleCop: "Ϩⲁⲛⲕⲉⲉⲩⲭⲏ ⲛⲉⲙ ϩⲁⲛⲥ̀ⲙⲟⲩ",
                    CanonicalOrder: 30,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "531-550",
                    Chunks: []),

                new SectionPackageDto(
                    Id: "sec-water-blessing",
                    ParentSectionId: "svc-blessings",
                    TitleEn: "Prayer on the Water (2-Col Cop/Ar)",
                    TitleAr: "صلاة على الماء",
                    TitleCop: "Ⲧⲉⲩⲭⲏ ⲉ̀ϫⲉⲛ ⲡⲓⲙⲱⲟⲩ",
                    CanonicalOrder: 10,
                    SlotKey: null,
                    LiturgicalRuleJson: null,
                    IsPinnedQuickJump: false,
                    SourcePageRange: "535",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "euch-water-01",
                            CanonicalOrder: 10,
                            Label: "Blessing of Water",
                            SpeakerRole: "P",
                            IsInaudible: false,
                            IsSeasonal: false,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["cop", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "P",
                                    Cop: "Ⲡϭ̅ⲥ̅ Ⲫϯ ⲡⲓⲡⲁⲛⲧⲟⲕⲣⲁⲧⲱⲣ ⲥ̀ⲙⲟⲩ ⲉ̀ⲡⲁⲓⲙⲱⲟⲩ ⲫⲁⲓ.",
                                    Ar: "أيها الرب الإله ضابط الكل بارك هذا الماء.")
                            ])
                    ])
            ]);

        var katameros = new BookPackageDto(
            SchemaVersion: BookImportExportService.CurrentSchemaVersion,
            Book: new BookDto(
                Id: "katameros",
                TitleEn: "Annual Katameros (Sample)",
                TitleAr: "القطمارس السنوي (نموذج)",
                TitleCop: "Ⲡⲓⲕⲁⲧⲁⲙⲉⲣⲟⲥ",
                BookType: "DailyReadings",
                CanonicalOrder: 20,
                DefaultColumns: ["en", "ar"]),
            Sections:
            [
                new SectionPackageDto(
                    Id: "kat-02-15",
                    ParentSectionId: null,
                    TitleEn: "15 Babah — Daily Liturgy Gospel",
                    TitleAr: "١٥ بابة — إنجيل القداس",
                    TitleCop: null,
                    CanonicalOrder: 10,
                    SlotKey: null,
                    LiturgicalRuleJson: "{\"matchMode\":\"any\",\"rules\":[{\"copticDate\":\"02-15\"}],\"priority\":100}",
                    IsPinnedQuickJump: false,
                    SourcePageRange: "Babah 15",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "kat-02-15-01",
                            CanonicalOrder: 10,
                            Label: "Gospel Reading",
                            SpeakerRole: "R",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "R",
                                    En: "A reading from the Holy Gospel according to St. Luke: Blessed are those who hear the word of God and keep it.",
                                    Ar: "فصل من بشارة الإنجيل لمعلمنا مار لوقا البشير: طوبى للذين يسمعون كلام الله ويحفظونه.")
                            ])
                    ]),
                new SectionPackageDto(
                    Id: "kat-04-29",
                    ParentSectionId: null,
                    TitleEn: "29 Kiahk — Feast of the Nativity Gospel",
                    TitleAr: "٢٩ كيهك — إنجيل عيد الميلاد المجيد",
                    TitleCop: null,
                    CanonicalOrder: 20,
                    SlotKey: null,
                    LiturgicalRuleJson: "{\"matchMode\":\"any\",\"rules\":[{\"copticDate\":\"04-29\"}],\"priority\":100}",
                    IsPinnedQuickJump: false,
                    SourcePageRange: "Kiahk 29",
                    Chunks:
                    [
                        new ChunkPackageDto(
                            Id: "kat-04-29-01",
                            CanonicalOrder: 10,
                            Label: "Nativity Gospel Reading",
                            SpeakerRole: "R",
                            IsInaudible: false,
                            IsSeasonal: true,
                            LiturgicalRuleJson: null,
                            CrossRefSectionId: null,
                            Columns: ["en", "ar"],
                            Blocks:
                            [
                                new ChunkBlock(
                                    Type: "verse",
                                    Speaker: "R",
                                    En: "Now after Jesus was born in Bethlehem of Judea in the days of Herod the king, behold, wise men from the East came to Jerusalem.",
                                    Ar: "ولما ولد يسوع في بيت لحم اليهودية في أيام هيرودس الملك، إذا مجوس من المشرق قد جاءوا إلى أورشليم.")
                            ])
                    ])
            ]);

        var variables = new List<LiturgicalVariablePackageDto>
        {
            new(
                Key: "ChristAction",
                Description: "Seasonal Christological action phrase in 'for Thou (...) and saved us'",
                Category: "Seasonal",
                Options:
                [
                    new("christ-nativity", 100, "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"04-28\",\"to\":\"05-06\"}}]}", "was born", "ⲁⲩⲙⲁⲥⲕ", "ولدت"),
                    new("christ-theophany", 95, "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"05-10\",\"to\":\"05-12\"}}]}", "was baptised", "ⲁⲕϭⲓⲱⲙⲥ", "اعتمدت"),
                    new("christ-cross", 90, "{\"matchMode\":\"any\",\"rules\":[{\"copticDate\":\"01-17\"},{\"copticDate\":\"07-10\"}]}", "was crucified", "ⲁⲩⲁϣⲕ", "صلبت"),
                    new("christ-risen", 80, "{\"matchMode\":\"any\",\"rules\":[{\"paschaOffsetRange\":{\"min\":0,\"max\":39}},{\"copticDayOfMonth\":29,\"excludeMonths\":[5,6]}]}", "has risen", "ⲁⲕⲧⲱⲛⲕ", "قمت"),
                    new("christ-default", 0, null, "hast come", "ⲁⲕⲓ̀", "أتيت")
                ]),
            new(
                Key: "SeasonalBlessing",
                Description: "Annual agricultural blessing (Seeds, Air, Waters) by Coptic date range",
                Category: "Seasonal",
                Options:
                [
                    new("blessing-seeds", 50, "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"02-10\",\"to\":\"05-10\"}}]}", "bless the seeds and the herbs", "ⲥ̀ⲙⲟⲩ ⲉ̀ⲛⲓⲥⲓϯ ⲛⲉⲙ ⲛⲓⲥⲓⲙ", "بارك الزروع والعشب ونبات الحقل"),
                    new("blessing-air", 50, "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"05-11\",\"to\":\"10-11\"}}]}", "bless the air of heaven and the fruits of the earth", "ⲥ̀ⲙⲟⲩ ⲉ̀ⲛⲓⲁ̀ⲏⲣ ⲛ̀ⲧⲉ ⲧ̀ⲫⲉ", "بارك أهوية السماء وثمرات الأرض"),
                    new("blessing-waters", 50, "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"10-12\",\"to\":\"02-09\"}}]}", "bless the waters of the rivers", "ⲥ̀ⲙⲟⲩ ⲉ̀ⲛⲓⲙⲱⲟⲩ ⲛ̀ⲧⲉ ⲛⲓⲓⲁⲣⲱⲟⲩ", "بارك مياه الأنهار")
                ])
        };

        var profile = new List<ChurchProfileEntry>
        {
            new("PopeName", "Pope Abba Tawadros II", "Ⲡⲁⲡⲁ Ⲁⲃⲃⲁ Ⲑⲉⲟ̀ⲇⲱⲣⲟⲥ", "البابا الأنبا تواضروس الثاني"),
            new("BishopName", "our Bishop Abba (...)", "ⲡⲉⲛⲓⲱⲧ ⲛ̀ⲉ̀ⲡⲓⲥⲕⲟⲡⲟⲥ Ⲁⲃⲃⲁ (...)", "أبينا الأسقف الأنبا (...)"),
            new("ChurchTitle", "Coptic Orthodox Church", "Ϯⲉⲕⲕⲗⲏⲥⲓⲁ ⲛ̀ⲟⲣⲑⲟⲇⲟⲝⲟⲥ", "الكنيسة القبطية الأرثوذكسية")
        };

        return new LibraryBackupDto(
            SchemaVersion: BookImportExportService.CurrentSchemaVersion,
            Books: [euchologion, katameros],
            LiturgicalVariables: variables,
            ChurchProfile: profile);
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var sample = CreateSampleLibrary();
        await importExport.ImportLibraryAsync(sample, ct);

        var state = await liveStateRepository.GetAsync(ct);
        if (string.IsNullOrEmpty(state.ActiveChunkId))
        {
            await liveStateRepository.UpdateAsync(s => s with { ActiveChunkId = "euch-thanks-01" }, ct);
        }
    }
}
