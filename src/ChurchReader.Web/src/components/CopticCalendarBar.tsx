import { useState } from 'react';
import type { LiturgicalDayInfo } from '../types/live';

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

interface CopticCalendarBarProps {
  liturgicalDay?: LiturgicalDayInfo | null;
  copticDateOverride?: string | null;
  useVespersNextDay: boolean;
  canControl: boolean;
  busy: boolean;
  onUpdateCalendar: (copticDateOverride: string | null, useVespersNextDay: boolean) => void;
}

export function CopticCalendarBar({
  liturgicalDay,
  copticDateOverride,
  useVespersNextDay,
  canControl,
  busy,
  onUpdateCalendar
}: CopticCalendarBarProps) {
  const [modalOpen, setModalOpen] = useState(false);
  const [customYear, setCustomYear] = useState(liturgicalDay?.copticDate.year ?? 1743);
  const [customMonth, setCustomMonth] = useState(liturgicalDay?.copticDate.month ?? 1);
  const [customDay, setCustomDay] = useState(liturgicalDay?.copticDate.day ?? 1);

  if (!liturgicalDay) return null;

  const isOverridden = Boolean(copticDateOverride);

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
    onUpdateCalendar(iso, false);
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
        <span className="cr-cal-pill">{liturgicalDay.tune} Tune</span>
        <span className="cr-cal-pill">
          {AGRI_LABELS[liturgicalDay.agriculturalPeriod] ?? liturgicalDay.agriculturalPeriod}
        </span>
        {isOverridden && (
          <span className="cr-cal-pill cr-cal-override-pill" data-testid="coptic-override-pill">
            Override Active
          </span>
        )}
      </div>

      <div className="cr-calendar-actions">
        <button
          type="button"
          className={`cr-btn cr-btn-sm ${useVespersNextDay ? 'cr-btn-primary' : ''}`}
          disabled={!canControl || busy || isOverridden}
          onClick={() => onUpdateCalendar(null, !useVespersNextDay)}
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
            onClick={() => onUpdateCalendar(null, false)}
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
                    onUpdateCalendar(preset.copticIso, false);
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
