import { useEffect, useRef, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { t } from './i18n/core';

type Progress = { completedDays: number; totalDays: number; stage: string };
export function useDiagnosticRequest<T>(url: string | null) {
  const [result, setResult] = useState<T | null>(null);
  const [failed, setFailed] = useState(false);
  const [timedOut, setTimedOut] = useState(false);
  const [cancelled, setCancelled] = useState(false);
  const [progress, setProgress] = useState<Progress | null>(null);
  const [attempt, setAttempt] = useState(0);
  const active = useRef<AbortController | null>(null);
  useEffect(() => {
    if (!url) return;
    const request = new AbortController(); active.current = request;
    setResult(null); setFailed(false); setTimedOut(false); setCancelled(false); setProgress(null);
    async function load() {
      const response = await sessionFetch(url!, { signal: request.signal, cache: 'no-store' });
      if (!response.ok || !response.body) throw new Error('request_failed');
      const reader = response.body.getReader(); const decoder = new TextDecoder(); let buffer = ''; let received = false;
      try {
        while (true) {
          const { value, done } = await reader.read();
          if (request.signal.aborted) return;
          buffer += decoder.decode(value, { stream: !done });
          let end: number;
          while ((end = buffer.indexOf('\n')) >= 0) {
            const line = buffer.slice(0, end); buffer = buffer.slice(end + 1);
            if (!line.trim()) continue;
            const message = JSON.parse(line) as { type: string; progress: Progress; result: T; errorCode: string };
            if (message.type === 'error') throw new Error(message.errorCode);
            if (message.type === 'progress') setProgress(message.progress);
            if (message.type === 'result') { received = true; setResult(message.result); }
          }
          if (done) break;
        }
        if (!received || buffer.trim()) throw new Error('incomplete_response');
      } finally { reader.releaseLock(); }
    }
    void load().catch(error => {
      if (!request.signal.aborted) { setFailed(true); setResult(null); setTimedOut(error instanceof Error && error.message === 'diagnostic_timeout'); }
    });
    return () => { request.abort(); if (active.current === request) active.current = null; };
  }, [url, attempt]);
  function cancel() { active.current?.abort(); setCancelled(true); }
  return { result, setResult, failed, setFailed, timedOut, cancelled, progress, cancel, reload: () => setAttempt(n => n + 1) };
}
export function DiagnosticRequestStatus({ request }: { request: {
  cancelled: boolean; progress: Progress | null; cancel: () => void; reload: () => void;
} }) {
  if (request.cancelled) return <div><p role="status">{t('Berechnung abgebrochen. Es wird kein Teilergebnis angezeigt.')}</p><Button onClick={request.reload}>{t('Neu laden')}</Button></div>;
  const p = request.progress;
  return <div className="diagnostic-progress"><p role="status" aria-live="polite">{t(!p || p.stage === 'waiting' ? 'Berechnung wird vorbereitet.'
    : p.stage === 'checking' ? 'Gespeicherte Tageswerte werden geprüft.'
    : p.stage === 'finalizing' ? 'Ergebnis wird zusammengestellt.' : 'Zeitabschnitte verarbeitet: {0} von {1}.', [p?.completedDays ?? 0, p?.totalDays ?? 0])}</p>
    <progress aria-label={t('Fortschritt der Berechnung')} max={p?.totalDays || 1} value={p && p.stage === 'processing' ? p.completedDays : undefined} />
    <p className="settings-help">{t('Der Fortschritt zählt verarbeitete Zeitabschnitte, nicht die Messdatenabdeckung. Fehlende Messwerte werden nicht ergänzt.')}</p>
    <Button onClick={request.cancel}>{t('Berechnung abbrechen')}</Button></div>;
}
