import type { LiturgicalDayInfo, MultilingualTitle } from '../types/live';

interface StandbyScreenProps {
  churchTitle?: MultilingualTitle | null;
  liturgicalDay?: LiturgicalDayInfo | null;
}

export function StandbyScreen({ churchTitle, liturgicalDay }: StandbyScreenProps) {
  return (
    <main className="cr-standby-screen" data-testid="standby-screen" aria-label="Standby screen">
      <img
        src="/icons/church-cross.svg"
        alt="Coptic Cross"
        className="cr-standby-emblem"
      />
      <h1 className="cr-standby-title">{churchTitle?.en || 'ChurchReader'}</h1>
      {churchTitle?.cop && (
        <p className="cr-standby-title-cop" lang="cop">
          {churchTitle.cop}
        </p>
      )}
      {churchTitle?.ar && (
        <p className="cr-standby-title-ar" dir="rtl" lang="ar">
          {churchTitle.ar}
        </p>
      )}
      {liturgicalDay?.copticDate?.formattedEn && (
        <p className="cr-standby-date" data-testid="standby-coptic-date">
          {liturgicalDay.copticDate.formattedEn}
          {liturgicalDay.specialDayName ? ` · ${liturgicalDay.specialDayName}` : ''}
        </p>
      )}
    </main>
  );
}
