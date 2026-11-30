import { useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { SettingsHeader, SettingsToggle } from './SettingsUi';
import { Button } from './components/ui/button';
import { Input } from './components/ui/input';
import { t } from './i18n/core';

type McpConfig = { enabled: boolean; allowWrites: boolean; revision: number; endpoint?: string };
type Client = { clientId: string; displayName: string; redirectUris: string[] };

export function McpSettings({ csrfToken }: { csrfToken: string }) {
  const [saved, setSaved] = useState<McpConfig | null>(null);
  const [draft, setDraft] = useState<McpConfig | null>(null);
  const [clients, setClients] = useState<Client[]>([]);
  const [clientId, setClientId] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [redirectUri, setRedirectUri] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [message, setMessage] = useState('');
  async function request<T>(path: string, body?: unknown): Promise<T> {
    const response = await sessionFetch('/api/v1/settings/mcp' + path, body === undefined ? { cache: 'no-store' } : {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrfToken }, body: JSON.stringify(body)
    });
    if (!response.ok) throw Error(t(response.status === 409 ? 'Einstellungen wurden inzwischen geändert. Bitte neu laden.' : 'MCP-Anfrage fehlgeschlagen. Rechte und Eingaben prüfen.'));
    return response.status === 204 ? undefined as T : response.json();
  }
  async function load() {
    const value = await request<McpConfig>(''); setSaved(value); setDraft(value);
    setClients(await request<Client[]>('/clients'));
  }
  useEffect(() => { void load().catch(e => setError((e as Error).message)); }, [csrfToken]);
  async function act(action: () => Promise<void>) {
    setBusy(true); setError(''); setMessage('');
    try { await action(); } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  return <section className="panel settings-panel">
    <SettingsHeader title="MCP" description={t('KI-Clients mit dem Cockpit verbinden.')} />
    <div className="settings-panel-body">
      {error && <p role="alert" className="warning">{error}</p>}
      {message && <p role="status">{message}</p>}
      {draft && <form onSubmit={event => { event.preventDefault(); void act(async () => {
        const value = { ...await request<McpConfig>('', draft), endpoint: draft.endpoint }; setSaved(value); setDraft(value); setMessage(t('MCP-Einstellungen gespeichert. Sie gelten sofort und nach einem Neustart.'));
      }); }}>
        <SettingsToggle label={t('MCP-Server aktivieren')} description={t('Standardmäßig aus. Erlaubt angemeldeten Clients den Zugriff auf /mcp.')} checked={draft.enabled} disabled={busy} onChange={e => setDraft({ ...draft, enabled: e.target.checked })} />
        <SettingsToggle label={t('MCP-Schreibzugriff erlauben')} description={t('Standardmäßig aus. Zusätzlich sind Benutzerrechte, Client-Freigabe und die Bestätigung jeder Änderung erforderlich.')} checked={draft.allowWrites} disabled={busy || !draft.enabled} onChange={e => setDraft({ ...draft, allowWrites: e.target.checked })} />
        <p className="settings-callout warning" role="note">{t('Warnung: Der MCP-Schreibmodus kann Einstellungen und den Betrieb der Wärmepumpe verändern. Die Nutzung erfolgt auf eigenes Risiko und ohne Haftungsübernahme für daraus entstehende Schäden.')}</p>
        <p className="settings-help">{t('Beide Schalter werden dauerhaft gespeichert. Ausschalten sperrt weitere Aufrufe und verwirft offene MCP-Entwürfe.')}</p>
        <Button type="submit" disabled={busy || saved?.enabled === draft.enabled && saved?.allowWrites === draft.allowWrites}>{t('Einstellungen speichern')}</Button>
        <Button type="button" disabled={busy} onClick={() => void act(load)}>{t('Neu laden / Verwerfen')}</Button>
      </form>}
      <hr />
      <h3>{t('MCP-Clients')}</h3>
      <p className="settings-help">{t('Client-ID und exakte Rückleitungs-URL aus dem MCP-Client übernehmen. Die Anmeldung erfolgt anschließend mit einem Cockpit-Konto im Browser.')}</p>
      {saved?.endpoint && <p><code>{saved.endpoint}</code></p>}
      {clients.map(client => <div key={client.clientId}>
        <p>{client.displayName} · <code>{client.clientId}</code></p>
        {client.redirectUris.map(uri => <p key={uri}><code>{uri}</code></p>)}
        <Button type="button" disabled={busy} onClick={() => void act(async () => {
          await request('/clients/' + encodeURIComponent(client.clientId) + '/revoke', {}); setMessage(t('Client-Freigaben widerrufen. Eine neue Anmeldung und Zustimmung sind erforderlich.'));
        })}>{t('Client-Freigaben widerrufen')}</Button>
      </div>)}
      <form onSubmit={event => { event.preventDefault(); void act(async () => {
        await request('/clients', { clientId, displayName, redirectUri }); setClientId(''); setDisplayName(''); setRedirectUri(''); await load();
      }); }}>
        <label className="settings-field"><span>Client-ID</span><Input required maxLength={64} pattern="[A-Za-z0-9_-]+" value={clientId} disabled={busy} onChange={e => setClientId(e.target.value)} /></label>
        <label className="settings-field"><span>{t('Anzeigename')}</span><Input required maxLength={80} value={displayName} disabled={busy} onChange={e => setDisplayName(e.target.value)} /></label>
        <label className="settings-field"><span>{t('Rückleitungs-URL')}</span><Input required type="url" value={redirectUri} disabled={busy} onChange={e => setRedirectUri(e.target.value)} /></label>
        <Button type="submit" disabled={busy}>{t('MCP-Client registrieren')}</Button>
      </form>
    </div>
  </section>;
}
