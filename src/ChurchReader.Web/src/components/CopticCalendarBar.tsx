import { useEffect, useState } from 'react';
import { adminApi, type CopticSeasonDefinition } from '../api/adminApi';
import type { LiturgicalDayInfo } from '../types/live';

const FALLBACK_SEASONS: CopticSeasonDefinition[] = [
  { id: 'Annual', nameEn: 'Annual Season', nameAr: 'السنوي', category: 'Annual', typicalDates: 'Standard days', impliedSeasons: [] },
  { id: 'Nairouz', nameEn: 'Feast of El-Nairouz', nameAr: 'عيد النيروز', category: 'Season', typicalDates: '1–16 Tout', impliedSeasons: [] },
  { id: 'FeastOfTheCross', nameEn: 'Feast of the Glorious Cross', nameAr: 'عيد الصليب المجيد', category: 'MinorFeast', typicalDates: '17–19 Tout & 10 Baramhat', impliedSeasons: [] },
  { id: 'NativityFast', nameEn: 'Nativity Fast', nameAr: 'صوم الميلاد المجيد', category: 'Fast', typicalDates: '16 Hatour – 28 Kiahk', impliedSeasons: [] },
  { id: 'Kiahk', nameEn: 'Month of Kiahk', nameAr: 'شهر كيهك', category: 'Season', typicalDates: '1–28 Kiahk', impliedSeasons: ['NativityFast'] },
  { id: 'NativityFeast', nameEn: 'Feast of the Nativity', nameAr: 'عيد الميلاد المجيد', category: 'MajorFeast', typicalDates: '29 Kiahk – 6 Touba', impliedSeasons: [] },
  { id: 'Theophany', nameEn: 'Feast of the Theophany', nameAr: 'عيد الغطاس المجيد', category: 'MajorFeast', typicalDates: '11–12 Touba', impliedSeasons: [] },
  { id: 'NinevehFast', nameEn: 'Fast of Nineveh', nameAr: 'صوم يونان', category: 'Fast', typicalDates: 'Pascha −69 to −66', impliedSeasons: [] },
  { id: 'GreatLent', nameEn: 'Great Lent', nameAr: 'الصوم الكبير المقدس', category: 'Fast', typicalDates: 'Pascha −56 to −9', impliedSeasons: [] },
  { id: 'LazarusSaturday', nameEn: 'Lazarus Saturday', nameAr: 'سبت لعازر', category: 'Season', typicalDates: 'Pascha −8', impliedSeasons: [] },
  { id: 'PalmSunday', nameEn: 'Palm Sunday', nameAr: 'أحد الشعانين', category: 'MajorFeast', typicalDates: 'Pascha −7', impliedSeasons: [] },
  { id: 'HolyPascha', nameEn: 'Holy Pascha Week', nameAr: 'أسبوع الآلام المقدس', category: 'Fast', typicalDates: 'Pascha −6 to −1', impliedSeasons: [] },
  { id: 'Resurrection', nameEn: 'Feast of the Resurrection', nameAr: 'عيد القيامة المجيد', category: 'MajorFeast', typicalDates: 'Pascha Sunday', impliedSeasons: ['Holy50Days'] },
  { id: 'Holy50Days', nameEn: 'Holy Fifty Days', nameAr: 'الخماسين المقدسة', category: 'Season', typicalDates: 'Pascha to Pentecost', impliedSeasons: [] },
  { id: 'Ascension', nameEn: 'Feast of the Ascension', nameAr: 'عيد الصعود المجيد', category: 'MajorFeast', typicalDates: 'Pascha +39', impliedSeasons: ['Holy50Days'] },
  { id: 'Pentecost', nameEn: 'Feast of Pentecost', nameAr: 'عيد العنصرة المجيد', category: 'MajorFeast', typicalDates: 'Pascha +49', impliedSeasons: ['Holy50Days'] },
  { id: 'ApostlesFast', nameEn: "Apostles' Fast", nameAr: 'صوم الرسل', category: 'Fast', typicalDates: 'After Pentecost – 4 Abib', impliedSeasons: [] },
  { id: 'ApostlesFeast', nameEn: 'Feast of the Apostles', nameAr: 'عيد الرسل', category: 'MinorFeast', typicalDates: '5 Abib', impliedSeasons: [] },
  { id: 'StMaryFast', nameEn: "St. Mary's Fast", nameAr: 'صوم السيدة العذراء', category: 'Fast', typicalDates: '1–15 Mesra', impliedSeasons: [] },
  { id: 'StMaryAssumption', nameEn: 'Assumption of St. Mary', nameAr: 'عيد صعود جسد العذراء', category: 'MinorFeast', typicalDates: '16 Mesra', impliedSeasons: [] }
];

const COPTIC_MONTHS = [
  'Tout',
  'Babah',
  'Hatour',
  'Kiahk',
  'Touba',
  'Amsheer',
  'Baramhat',
  'Baramouda',
  'Bashans',
  'Baouna',
  'Abib',
  'Mesra',
  'Nasie'
];

const SEASON_PRESETS: { label: string; copticIso: string | null }[] = [
  { label: 'Today (Auto)', copticIso: null },
  { label: '15 Babah (Annual · Seeds)', copticIso: '1741-02-15' },
  { label: '29 Kiahk (Nativity)', copticIso: '1741-04-29' },
  { label: '11 Touba (Theophany · Air)', copticIso: '1741-05-11' },
  { label: '17 Tout (Cross · Waters)', copticIso: '1741-01-17' },
  { label: '29 Baramhat (29th · Risen)', copticIso: '1741-07-29' },
  { label: 'Great Lent Sunday', copticIso: '1741-07-14' }
];

const AGRI_LABELS: Record<string, string> = {
  SeedsAndHerbs: 'Seeds & Herbs',
  AirOfHeaven: 'Air of Heaven',
  WatersOfRivers: 'Waters of the Rivers'
};

const DAYS_OF_WEEK: { id: string; label: string }[] = [
  { id: 'Sunday', label: 'Sunday (Adam)' },
  { id: 'Monday', label: 'Monday (Adam)' },
  { id: 'Tuesday', label: 'Tuesday (Adam)' },
  { id: 'Wednesday', label: 'Wednesday (Watos)' },
  { id: 'Thursday', label: 'Thursday (Watos)' },
  { id: 'Friday', label: 'Friday (Watos)' },
  { id: 'Saturday', label: 'Saturday (Watos)' }
];

interface CopticCalendarBarProps {
  liturgicalDay?: LiturgicalDayInfo | null;
  copticDateOverride?: string | null;
  seasonOverride?: string | null;
  dayOfWeekOverride?: string | null;
  useVespersNextDay: boolean;
  canControl: boolean;
  busy: boolean;
  disableNetwork?: boolean;
  onUpdateCalendar: (
    copticDateOverride: string | null,
    useVespersNextDay: boolean,
    seasonOverride?: string | null,
    dayOfWeekOverride?: string | null
  ) => void;
}

export function CopticCalendarBar({
  liturgicalDay,
  copticDateOverride,
  seasonOverride,
  dayOfWeekOverride,
  useVespersNextDay,
  canControl,
  busy,
  disableNetwork = false,
  onUpdateCalendar
}: CopticCalendarBarProps) {
  const [modalOpen, setModalOpen] = useState(false);
  const [seasons, setSeasons] = useState<CopticSeasonDefinition[]>(FALLBACK_SEASONS);
  const [customYear, setCustomYear] = useState(liturgicalDay?.copticDate.year ?? 1743);
  const [customMonth, setCustomMonth] = useState(liturgicalDay?.copticDate.month ?? 1);
  const [customDay, setCustomDay] = useState(liturgicalDay?.copticDate.day ?? 1);

  useEffect(() => {
    if (disableNetwork) return;
    adminApi
      .getSeasons()
      .then((res) => {
        if (res.seasons?.length) setSeasons(res.seasons);
      })
      .catch(() => {});
  }, [disableNetwork]);

  if (!liturgicalDay) return null;

  const isDateOverridden = Boolean(copticDateOverride);
  const isSeasonOverridden = Boolean(seasonOverride);
  const isDowOverridden = Boolean(dayOfWeekOverride);
  const isOverridden = isDateOverridden || isSeasonOverridden || isDowOverridden;

  const openModal = () => {
    setCustomYear(liturgicalDay.copticDate.year);
    setCustomMonth(liturgicalDay.copticDate.month);
    setCustomDay(liturgicalDay.copticDate.day);
    setModalOpen(true);
  };

  const applyCustomDate = (e: React.FormEvent) => {
    e.preventDefault();
    const maxDay = customMonth === 13 ? 6 : 30;
    const clampedDay = Math.min(maxDay, Math.max(1, customDay));
    const iso = `${String(customYear).padStart(4, '0')}-${String(customMonth).padStart(2, '0')}-${String(clampedDay).padStart(2, '0')}`;
    onUpdateCalendar(iso, false, null, null);
    setModalOpen(false);
  };

  return (
    <section className="cr-calendar-bar" aria-label="Coptic Liturgical Calendar" data-testid="coptic-calendar-bar">
      <div className="cr-calendar-info">
        <span className="cr-cal-date" data-testid="coptic-date-label">
          📅 {liturgicalDay.copticDate.formattedEn}
        </span>
        <span className="cr-cal-date-ar" dir="rtl">
          {liturgicalDay.copticDate.formattedAr}
        </span>
        <span className="cr-cal-pill cr-cal-season" data-testid="coptic-season-badge">
          {liturgicalDay.specialDayName || liturgicalDay.primarySeason}
        </span>
        <span className="cr-cal-pill">{liturgicalDay.dayOfWeek} · {liturgicalDay.tune} Tune</span>
        <span className="cr-cal-pill">
          {AGRI_LABELS[liturgicalDay.agriculturalPeriod] ?? liturgicalDay.agriculturalPeriod}
        </span>
        {isOverridden && (
          <span className="cr-cal-pill cr-cal-override-pill" data-testid="coptic-override-pill">
            {isDowOverridden ? `Day: ${dayOfWeekOverride}` : isSeasonOverridden ? 'Season Override' : 'Override Active'}
          </span>
        )}
      </div>

      <div className="cr-calendar-actions">
        <label className="cr-season-select-wrap" title="Filter day-of-week prayers (e.g. Kiahk Psalmody) and Adam/Watos tune">
          <span className="cr-sr-only">Day of Week</span>
          <select
            className="cr-season-select"
            value={dayOfWeekOverride ?? ''}
            disabled={!canControl || busy}
            onChange={(e) => {
              const val = e.target.value || null;
              onUpdateCalendar(copticDateOverride ?? null, useVespersNextDay, seasonOverride ?? null, val);
            }}
            data-testid="dow-override-select"
            aria-label="Day of Week"
          >
            <option value="">Day: Auto ({liturgicalDay.dayOfWeek})</option>
            {DAYS_OF_WEEK.map((d) => (
              <option key={d.id} value={d.id}>
                {d.label}
              </option>
            ))}
          </select>
        </label>

        <label className="cr-season-select-wrap" title="Filter seasonal prayers and Next/Previous flow by Church Season">
          <span className="cr-sr-only">Church Season</span>
          <select
            className="cr-season-select"
            value={seasonOverride ?? ''}
            disabled={!canControl || busy}
            onChange={(e) => {
              const val = e.target.value || null;
              onUpdateCalendar(copticDateOverride ?? null, useVespersNextDay, val, dayOfWeekOverride ?? null);
            }}
            data-testid="season-override-select"
            aria-label="Church Season"
          >
            <option value="">Season: Auto ({liturgicalDay.primarySeason})</option>
            {seasons.map((s) => (
              <option key={s.id} value={s.id}>
                {s.nameEn} ({s.typicalDates})
              </option>
            ))}
          </select>
        </label>

        <button
          type="button"
          className={`cr-btn cr-btn-sm ${useVespersNextDay ? 'cr-btn-primary' : ''}`}
          disabled={!canControl || busy || isDateOverridden}
          onClick={() => onUpdateCalendar(null, !useVespersNextDay, seasonOverride ?? null, dayOfWeekOverride ?? null)}
          title="Shift liturgical day forward by +1 day for evening Vespers"
          data-testid="vespers-toggle-btn"
        >
          {useVespersNextDay ? '☾ Vespers (+1 Day) ON' : '☾ Vespers (+1 Day)'}
        </button>

        <button
          type="button"
          className="cr-btn cr-btn-sm"
          disabled={!canControl || busy}
          onClick={openModal}
          data-testid="open-calendar-modal-btn"
        >
          Change Date / Season
        </button>

        {isOverridden && (
          <button
            type="button"
            className="cr-btn cr-btn-sm cr-btn-ghost"
            disabled={!canControl || busy}
            onClick={() => onUpdateCalendar(null, false, null, null)}
            data-testid="reset-calendar-btn"
          >
            Reset to Today
          </button>
        )}
      </div>

      {modalOpen && (
        <div className="cr-modal-backdrop" role="dialog" aria-modal="true" data-testid="calendar-override-modal">
          <div className="cr-modal-card">
            <div className="cr-panel-header">
              <h2 className="cr-modal-title">Coptic Date &amp; Season Override</h2>
              <button type="button" className="cr-btn cr-btn-sm cr-btn-ghost" onClick={() => setModalOpen(false)}>
                ✕
              </button>
            </div>

            <p className="cr-muted cr-modal-sub">
              Quick presets for rehearsals or feast days (all seasonal sections &amp; dynamic hymn words update live):
            </p>

            <div className="cr-preset-grid">
              {SEASON_PRESETS.map((preset) => (
                <button
                  key={preset.label}
                  type="button"
                  className="cr-btn cr-btn-sm"
                  onClick={() => {
                    onUpdateCalendar(preset.copticIso, false, null, null);
                    setModalOpen(false);
                  }}
                  data-testid={`preset-${preset.copticIso ?? 'auto'}`}
                >
                  {preset.label}
                </button>
              ))}
            </div>

            <form className="cr-custom-date-form" onSubmit={applyCustomDate}>
              <label className="cr-field">
                <span>Coptic Month</span>
                <select
                  value={customMonth}
                  onChange={(e) => setCustomMonth(Number(e.target.value))}
                  data-testid="custom-coptic-month"
                >
                  {COPTIC_MONTHS.map((m, idx) => (
                    <option key={m} value={idx + 1}>
                      {idx + 1}. {m}
                    </option>
                  ))}
                </select>
              </label>

              <label className="cr-field">
                <span>Day</span>
                <input
                  type="number"
                  min={1}
                  max={customMonth === 13 ? 6 : 30}
                  value={customDay}
                  onChange={(e) => setCustomDay(Number(e.target.value))}
                  data-testid="custom-coptic-day"
                />
              </label>

              <label className="cr-field">
                <span>Coptic Year (AM)</span>
                <input
                  type="number"
                  min={1700}
                  max={1900}
                  value={customYear}
                  onChange={(e) => setCustomYear(Number(e.target.value))}
                  data-testid="custom-coptic-year"
                />
              </label>

              <button type="submit" className="cr-btn cr-btn-primary" data-testid="apply-custom-date-btn">
                Apply Date
              </button>
            </form>
          </div>
        </div>
      )}
    </section>
  );
}
