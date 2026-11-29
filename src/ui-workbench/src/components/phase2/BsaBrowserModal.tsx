import { useEffect, useMemo, useState } from 'react';
import { Archive, Download, FolderOpen, Search, X } from 'lucide-react';
import { callRpc } from '../../rpc/bridge';
import { useI18n } from '../../i18n/I18nContext';
import type { BsaEntryDto } from '../../types/workbench';

interface BsaBrowserModalProps {
  branchSlug: string;
  initialArchivePath?: string;
  onNotify: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
  onImported: () => Promise<void>;
  onClose: () => void;
}

/** Integrated .BSA archive browser allowing users to filter and import .pex, .txt, .json, .xml, and .dds entries directly. */
export function BsaBrowserModal({ branchSlug, initialArchivePath, onNotify, onImported, onClose }: BsaBrowserModalProps) {
  const { t } = useI18n();
  const [archivePath, setArchivePath] = useState(initialArchivePath ?? '');
  const [archiveName, setArchiveName] = useState('');
  const [entries, setEntries] = useState<BsaEntryDto[]>([]);
  const [filterText, setFilterText] = useState('');
  const [onlyImportable, setOnlyImportable] = useState(true);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [busy, onClose]);

  useEffect(() => {
    if (!initialArchivePath) return;
    let cancelled = false;
    setBusy(true);
    void callRpc<{ archivePath: string; archiveName: string; entries: BsaEntryDto[] }>('bsa.listEntries', { archivePath: initialArchivePath })
      .then((r) => {
        if (cancelled) return;
        setArchivePath(r.archivePath);
        setArchiveName(r.archiveName);
        setEntries(r.entries ?? []);
        setSelected(new Set());
      })
      .catch((e) => { if (!cancelled) onNotify('error', e instanceof Error ? e.message : String(e)); })
      .finally(() => { if (!cancelled) setBusy(false); });
    return () => { cancelled = true; };
  }, [initialArchivePath, onNotify]);

  const pickArchive = async () => {
    setBusy(true);
    try {
      const r = await callRpc<{ cancelled?: boolean; archivePath?: string; archiveName?: string; entries?: BsaEntryDto[] }>('bsa.pickAndList');
      if (r.cancelled || !r.archivePath) return;
      setArchivePath(r.archivePath);
      setArchiveName(r.archiveName ?? '');
      setEntries(r.entries ?? []);
      setSelected(new Set());
    } catch (e) {
      onNotify('error', e instanceof Error ? e.message : String(e));
    } finally { setBusy(false); }
  };

  const visible = useMemo(() => {
    const q = filterText.trim().toLowerCase();
    return entries.filter((e) => {
      if (onlyImportable && !e.importable) return false;
      return !q || e.virtualPath.toLowerCase().includes(q);
    });
  }, [entries, filterText, onlyImportable]);

  const togglePath = (vp: string) => {
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(vp)) next.delete(vp); else next.add(vp);
      return next;
    });
  };

  const importSelected = async () => {
    if (!archivePath || selected.size === 0) return;
    setBusy(true);
    try {
      const r = await callRpc<{ importedFiles: number; added: number; assetsAdded: number }>('bsa.importEntries', {
        branchSlug, archivePath, virtualPaths: Array.from(selected)
      });
      onNotify('success', `Imported ${r.importedFiles} file(s) from ${archiveName} (${r.added} strings, ${r.assetsAdded} texture tasks).`);
      await onImported();
      onClose();
    } catch (e) {
      onNotify('error', e instanceof Error ? e.message : String(e));
    } finally { setBusy(false); }
  };

  return (
    <div className="modal-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose(); }}>
      <div className="modal-box modal-box-wide">
        <div className="modal-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <Archive size={16} color="var(--accent)" />
            <h3 style={{ margin: 0 }}>{t('bsa.title')}</h3>
          </div>
          <button type="button" className="btn btn-sm" disabled={busy} onClick={onClose}><X size={13} /></button>
        </div>

        <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void pickArchive()}>
            <FolderOpen size={13} /> {t('bsa.pickArchive')}
          </button>
          <span className="mono truncate" style={{ flex: 1, fontSize: 11.5, color: 'var(--text-secondary)' }}>
            {archivePath || 'Select a Skyrim SE/LE .bsa archive to browse .pex, SkyUI .txt, .json, .xml, or .dds files...'}
          </span>
        </div>

        {entries.length > 0 && (
          <>
            <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <div style={{ position: 'relative', flex: 1, display: 'flex', alignItems: 'center' }}>
                <Search size={12} color="var(--text-muted)" style={{ position: 'absolute', left: 8 }} />
                <input className="input" style={{ width: '100%', paddingLeft: 26, height: 26 }} placeholder="Filter virtual paths (e.g. scripts/, translations/, .dds)..." value={filterText} onChange={(e) => setFilterText(e.target.value)} />
              </div>
              <label className="check-row" style={{ fontSize: 12 }}>
                <input type="checkbox" checked={onlyImportable} onChange={(e) => setOnlyImportable(e.target.checked)} />
                <span>Importable only (.pex/.txt/.json/.xml/.dds)</span>
              </label>
              <span className="mono" style={{ fontSize: 11, color: 'var(--text-muted)' }}>{visible.length} / {entries.length}</span>
            </div>

            <div className="preview-list" style={{ maxHeight: 320 }}>
              {visible.slice(0, 400).map((e) => (
                <label key={e.virtualPath} className="dict-lookup-row" style={{ cursor: e.importable ? 'pointer' : 'default' }}>
                  <input type="checkbox" disabled={!e.importable} checked={selected.has(e.virtualPath)} onChange={() => togglePath(e.virtualPath)} />
                  <span className="pill pill-untranslated mono" style={{ fontSize: 10 }}>{e.extension || 'file'}</span>
                  <span className="mono truncate" style={{ flex: 1 }}>{e.virtualPath}</span>
                </label>
              ))}
            </div>
          </>
        )}

        <div className="modal-footer">
          <button type="button" className="btn" disabled={busy} onClick={onClose}>{t('setup.cancel')}</button>
          <button type="button" className="btn btn-primary" disabled={busy || selected.size === 0} onClick={() => void importSelected()}>
            <Download size={13} /> {t('bsa.importSelected', { count: selected.size })}
          </button>
        </div>
      </div>
    </div>
  );
}
