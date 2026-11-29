import { BookOpen, FileCode2, Globe, Package, ShieldCheck, Sliders, Sparkles, Table2 } from 'lucide-react';
import { useI18n } from '../i18n/I18nContext';
import type { TranslationKey } from '../i18n/en';

interface GuideTipsViewProps {
  showOnStartup: boolean;
  onToggleShowOnStartup: (value: boolean) => void;
  onStartWorking: () => void;
  onOpenSettings: () => void;
}

const GUIDE_CARDS: Array<{ icon: typeof FileCode2; titleKey: TranslationKey; bodyKey: TranslationKey }> = [
  { icon: FileCode2, titleKey: 'guide.tip1Title', bodyKey: 'guide.tip1Body' },
  { icon: ShieldCheck, titleKey: 'guide.tip2Title', bodyKey: 'guide.tip2Body' },
  { icon: Table2, titleKey: 'guide.tip3Title', bodyKey: 'guide.tip3Body' },
  { icon: Sparkles, titleKey: 'guide.tip4Title', bodyKey: 'guide.tip4Body' },
  { icon: Package, titleKey: 'guide.tip5Title', bodyKey: 'guide.tip5Body' },
  { icon: Globe, titleKey: 'guide.tip6Title', bodyKey: 'guide.tip6Body' }
];

/** Dedicated first-run Tutorial & Tips view with persisted startup preference toggle. */
export function GuideTipsView(props: GuideTipsViewProps) {
  const { t } = useI18n();
  return (
    <main className="guide-view">
      <div className="guide-container">
        <header className="guide-header">
          <div>
            <div className="welcome-eyebrow mono" style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
              <BookOpen size={12} /> {t('guide.eyebrow')}
            </div>
            <h1 className="welcome-title" style={{ marginTop: 4 }}>{t('guide.title')}</h1>
            <p className="welcome-subtitle" style={{ marginTop: 6 }}>{t('guide.subtitle')}</p>
          </div>
          <div className="guide-header-actions">
            <label className="guide-startup-toggle">
              <input
                type="checkbox"
                checked={props.showOnStartup}
                onChange={(e) => props.onToggleShowOnStartup(e.target.checked)}
              />
              <span>{t('guide.showOnStartup')}</span>
            </label>
            <div style={{ display: 'flex', gap: 8 }}>
              <button type="button" className="btn" onClick={props.onOpenSettings}>
                <Sliders size={14} /> {t('guide.openSettings')}
              </button>
              <button type="button" className="btn btn-primary" onClick={props.onStartWorking}>
                {t('guide.startWorking')}
              </button>
            </div>
          </div>
        </header>

        <div className="guide-cards-grid">
          {GUIDE_CARDS.map((card) => {
            const Icon = card.icon;
            return (
              <article key={card.titleKey} className="guide-card">
                <div className="guide-card-head">
                  <span className="guide-icon-badge"><Icon size={15} /></span>
                  <h3>{t(card.titleKey)}</h3>
                </div>
                <p>{t(card.bodyKey)}</p>
              </article>
            );
          })}
        </div>
      </div>
    </main>
  );
}
