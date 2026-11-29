import { ArrowRight, BookOpen, Clock, FileCode2, FolderOpen, Plus, Trash2, Upload } from 'lucide-react';
import type { RecentProjectEntry } from '../types/workbench';
import { formatLocaleCode } from '../constants/languages';
import { useI18n } from '../i18n/I18nContext';

interface WelcomeHubProps {
  recentProjects: RecentProjectEntry[];
  onOpenPlugin: () => void;
  onOpenProject: () => void;
  onCreateEmptyWorkspace: () => void;
  onOpenGuide: () => void;
  onOpenRecent: (path: string) => void;
  onRemoveRecent: (path: string) => void;
}

/** Action-oriented start screen guiding new users straight from a Bethesda plugin (.esp/.esm/.esl) into translation. */
export function WelcomeHub(props: WelcomeHubProps) {
  const { t } = useI18n();
  return (
    <main className="welcome-hub">
      <div className="welcome-grid">
        <section className="welcome-primary">
          <div className="welcome-eyebrow mono">{t('welcome.eyebrow')}</div>
          <h1 className="welcome-title">{t('welcome.title')}</h1>
          <p className="welcome-subtitle">{t('welcome.subtitle')}</p>

          <div className="welcome-actions">
            <button type="button" className="btn btn-primary welcome-cta" onClick={props.onOpenPlugin}>
              <FileCode2 size={16} /> {t('welcome.ctaPlugin')}
            </button>
            <button type="button" className="btn welcome-cta-secondary" onClick={props.onOpenProject}>
              <FolderOpen size={15} /> {t('welcome.ctaProject')}
            </button>
            <button type="button" className="btn welcome-cta-secondary" onClick={props.onCreateEmptyWorkspace}>
              <Plus size={15} /> {t('welcome.ctaEmpty')}
            </button>
            <button type="button" className="btn welcome-cta-secondary" onClick={props.onOpenGuide}>
              <BookOpen size={15} /> {t('welcome.ctaGuide')}
            </button>
          </div>

          <div className="welcome-dropzone">
            <Upload size={16} />
            <div>
              <strong>{t('welcome.dropTitle')}</strong>
              <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{t('welcome.dropHint')}</div>
            </div>
          </div>

          <ol className="welcome-steps">
            <li><span className="step-num mono">1</span><span><strong>{t('welcome.step1Title')}</strong> — {t('welcome.step1Desc')}</span></li>
            <li><span className="step-num mono">2</span><span><strong>{t('welcome.step2Title')}</strong> — {t('welcome.step2Desc')}</span></li>
            <li><span className="step-num mono">3</span><span><strong>{t('welcome.step3Title')}</strong> — {t('welcome.step3Desc')}</span></li>
          </ol>
        </section>

        <aside className="welcome-recents">
          <div className="section-label">
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}><Clock size={12} /> {t('welcome.recentTitle')}</span>
            <span className="mono">{props.recentProjects.length}</span>
          </div>
          {props.recentProjects.length === 0 ? (
            <div className="welcome-empty-recents">{t('welcome.recentEmpty')}</div>
          ) : (
            <div className="recent-list">
              {props.recentProjects.map((item) => (
                <div key={item.path} className="recent-item">
                  <button type="button" className="recent-item-btn" onClick={() => props.onOpenRecent(item.path)} title={item.path}>
                    <div className="recent-item-head">
                      <strong className="truncate">{item.name}</strong>
                      <span className="pill pill-humanedited mono">
                        {formatLocaleCode(item.sourceLocale)} <ArrowRight size={9} /> {formatLocaleCode(item.targetLocale)}
                      </span>
                    </div>
                    <div className="mono truncate recent-item-path">{item.path}</div>
                  </button>
                  <button type="button" className="copy-chip-btn" title="Remove" onClick={() => props.onRemoveRecent(item.path)}>
                    <Trash2 size={13} />
                  </button>
                </div>
              ))}
            </div>
          )}
        </aside>
      </div>
    </main>
  );
}
