import { useCallback, useEffect, useRef, useState } from 'react';
import { FileAudio, FolderOpen, Pause, Play, RefreshCw, Repeat, Volume2 } from 'lucide-react';
import { callRpc } from '../../rpc/bridge';
import { useI18n } from '../../i18n/I18nContext';
import type { TranslationUnitRowDto, VoiceAudioResultDto } from '../../types/workbench';

interface DialogueAudioPlayerProps {
  branchSlug: string;
  unit: TranslationUnitRowDto;
  onDurationResolved?: (durationMs: number | null) => void;
  onNotify?: (kind: 'info' | 'success' | 'warn' | 'error', msg: string) => void;
}

const SPEED_OPTIONS = [0.75, 1.0, 1.25] as const;

function formatTimeSec(sec: number): string {
  if (!Number.isFinite(sec) || sec < 0) return '0:00.0';
  const mins = Math.floor(sec / 60);
  const rem = sec - mins * 60;
  return `${mins}:${rem < 10 ? '0' : ''}${rem.toFixed(1)}`;
}

/**
 * Interactive dialogue voice player resolving .FUZ / .XWM / .WAV audio from loose sound/voice folders or .BSA archives,
 * rendering real PCM waveform peaks, scrubbing, speed controls, and Alt+P playback shortcut.
 */
export function DialogueAudioPlayer({ branchSlug, unit, onDurationResolved, onNotify }: DialogueAudioPlayerProps) {
  const { t } = useI18n();
  const audioRef = useRef<HTMLAudioElement | null>(null);
  const [loading, setLoading] = useState(false);
  const [voice, setVoice] = useState<VoiceAudioResultDto | null>(null);
  const [playing, setPlaying] = useState(false);
  const [currentSec, setCurrentSec] = useState(0);
  const [durationSec, setDurationSec] = useState(0);
  const [speedIdx, setSpeedIdx] = useState(1);
  const [loop, setLoop] = useState(false);

  const resolveVoice = useCallback(async () => {
    if (!branchSlug || !unit) return;
    setLoading(true);
    setPlaying(false);
    setCurrentSec(0);
    try {
      const res = await callRpc<VoiceAudioResultDto>('audio.resolveUnitVoice', { branchSlug, unitId: unit.unitId });
      setVoice(res);
      if (res.found && res.durationMs && res.durationMs > 0) {
        setDurationSec(res.durationMs / 1000);
        onDurationResolved?.(res.durationMs);
      } else {
        setDurationSec(unit.fuzDurationMs ? unit.fuzDurationMs / 1000 : 0);
        onDurationResolved?.(null);
      }
    } catch (e) {
      setVoice({ found: false, error: e instanceof Error ? e.message : String(e) });
      onDurationResolved?.(null);
    } finally {
      setLoading(false);
    }
  }, [branchSlug, unit.unitId, unit.fuzDurationMs, onDurationResolved]);

  useEffect(() => {
    void resolveVoice();
  }, [resolveVoice]);

  const togglePlay = useCallback(() => {
    const el = audioRef.current;
    if (!el || !voice?.playable || !voice.audioDataUrl) return;
    if (el.paused) {
      el.playbackRate = SPEED_OPTIONS[speedIdx];
      el.loop = loop;
      void el.play().catch(() => {});
    } else {
      el.pause();
    }
  }, [voice, speedIdx, loop]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.altKey && e.key.toLowerCase() === 'p') {
        e.preventDefault();
        togglePlay();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [togglePlay]);

  useEffect(() => {
    if (audioRef.current) {
      audioRef.current.playbackRate = SPEED_OPTIONS[speedIdx];
      audioRef.current.loop = loop;
    }
  }, [speedIdx, loop]);

  const handlePickVoiceFolder = async () => {
    try {
      const r = await callRpc<{ cancelled?: boolean; addedRoot?: string }>('audio.pickVoiceRoot');
      if (r.cancelled || !r.addedRoot) return;
      onNotify?.('success', `Added voice root: ${r.addedRoot}`);
      await resolveVoice();
    } catch (e) {
      onNotify?.('error', e instanceof Error ? e.message : String(e));
    }
  };

  const handleOpenManualAudio = async () => {
    try {
      const r = await callRpc<{ cancelled?: boolean; audio?: VoiceAudioResultDto }>('audio.loadFile');
      if (r.cancelled || !r.audio) return;
      setVoice(r.audio);
      setPlaying(false);
      setCurrentSec(0);
      if (r.audio.durationMs) {
        setDurationSec(r.audio.durationMs / 1000);
        onDurationResolved?.(r.audio.durationMs);
      }
    } catch (e) {
      onNotify?.('error', e instanceof Error ? e.message : String(e));
    }
  };

  const seekToFraction = (fraction: number) => {
    const el = audioRef.current;
    const total = el && Number.isFinite(el.duration) && el.duration > 0 ? el.duration : durationSec;
    if (!el || total <= 0) return;
    const next = Math.max(0, Math.min(total, fraction * total));
    el.currentTime = next;
    setCurrentSec(next);
  };

  const peaks = voice?.waveformPeaks?.length ? voice.waveformPeaks : Array.from({ length: 36 }, (_, i) => 0.18 + ((i * 7) % 10) * 0.04);
  const progress = durationSec > 0 ? Math.min(1, currentSec / durationSec) : 0;

  return (
    <div className="card voice-player-card" data-testid="dialogue-audio-player">
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 6, marginBottom: 6 }}>
        <div className="section-label" style={{ marginBottom: 0 }}>
          <Volume2 size={12} /> {t('audio.title')}
        </div>
        <div style={{ display: 'flex', gap: 4 }}>
          <button type="button" className="btn btn-sm" onClick={() => void handlePickVoiceFolder()} title={t('audio.pickFolderTitle')}>
            <FolderOpen size={11} /> {t('audio.voiceFolder')}
          </button>
          <button type="button" className="btn btn-sm" onClick={() => void handleOpenManualAudio()} title={t('audio.openFileTitle')}>
            <FileAudio size={11} />
          </button>
          <button type="button" className="btn btn-sm" disabled={loading} onClick={() => void resolveVoice()} title={t('audio.refresh')}>
            <RefreshCw size={11} />
          </button>
        </div>
      </div>

      {voice?.playable && voice.audioDataUrl ? (
        <>
          <audio
            ref={audioRef}
            src={voice.audioDataUrl}
            onPlay={() => setPlaying(true)}
            onPause={() => setPlaying(false)}
            onEnded={() => setPlaying(false)}
            onLoadedMetadata={(e) => {
              const d = e.currentTarget.duration;
              if (Number.isFinite(d) && d >= 0.05) setDurationSec(d);
            }}
            onTimeUpdate={(e) => setCurrentSec(e.currentTarget.currentTime)}
          />

          <div className="voice-controls-row">
            <button
              type="button"
              className="btn btn-sm btn-primary"
              style={{ width: 28, padding: 0, justifyContent: 'center' }}
              onClick={togglePlay}
              title="Play / Pause (Alt+P)"
              aria-label={playing ? 'Pause voice audio' : 'Play voice audio'}
            >
              {playing ? <Pause size={12} /> : <Play size={12} />}
            </button>

            <div
              className="voice-waveform"
              role="slider"
              aria-label="Audio timeline"
              aria-valuemin={0}
              aria-valuemax={Math.round(durationSec * 100)}
              aria-valuenow={Math.round(currentSec * 100)}
              tabIndex={0}
              onClick={(e) => {
                const rect = e.currentTarget.getBoundingClientRect();
                seekToFraction((e.clientX - rect.left) / Math.max(1, rect.width));
              }}
            >
              {peaks.map((amp, i) => {
                const barFrac = i / peaks.length;
                const played = barFrac <= progress && progress > 0;
                return (
                  <span
                    key={i}
                    className={`voice-bar ${played ? 'played' : ''}`}
                    style={{ height: `${Math.round(Math.max(14, amp * 100))}%` }}
                  />
                );
              })}
            </div>

            <button
              type="button"
              className="btn btn-sm mono"
              style={{ minWidth: 40, justifyContent: 'center' }}
              onClick={() => setSpeedIdx((i) => (i + 1) % SPEED_OPTIONS.length)}
              title="Playback speed"
            >
              {SPEED_OPTIONS[speedIdx]}x
            </button>
            <button
              type="button"
              className={`btn btn-sm ${loop ? 'btn-active-subtle' : ''}`}
              onClick={() => setLoop((v) => !v)}
              title={t('audio.loop')}
              aria-label={t('audio.loop')}
            >
              <Repeat size={11} />
            </button>
          </div>

          <div className="voice-meta-row mono">
            <span>{formatTimeSec(currentSec)} / {formatTimeSec(durationSec)}</span>
            <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
              {voice.originalFormat && <span className="pill pill-humanedited">{voice.originalFormat}</span>}
              {voice.hasLipSync && <span className="pill pill-approved">LIP</span>}
              <span className="pill pill-untranslated">{voice.sourceKind === 'bsa' ? `BSA · ${voice.archiveName}` : 'Loose'}</span>
            </div>
          </div>
          {voice.virtualPath && (
            <div className="mono truncate" style={{ fontSize: 10, color: 'var(--text-muted)', marginTop: 3 }} title={voice.virtualPath}>
              {voice.virtualPath}
            </div>
          )}
        </>
      ) : (
        <div style={{ fontSize: 11.5, color: 'var(--text-muted)', display: 'flex', flexDirection: 'column', gap: 4 }}>
          {loading ? (
            <span>{t('audio.loading')}</span>
          ) : voice?.error ? (
            <span style={{ color: 'var(--pill-err-fg)' }}>{voice.error}</span>
          ) : (
            <>
              <span>{t('audio.notFound')}</span>
              {voice?.expectedHint && (
                <code className="mono truncate" style={{ fontSize: 10, color: 'var(--text-secondary)' }} title={voice.expectedHint}>
                  {voice.expectedHint}
                </code>
              )}
            </>
          )}
        </div>
      )}
    </div>
  );
}
