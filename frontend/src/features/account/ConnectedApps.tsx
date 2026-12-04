import { useEffect, useRef, useState } from 'react';
import { apiRequest, apiResource, problemMessage, type AccountSchemas } from '../../shared/api/client';
import { Button, Dialog, StatusNotice } from '../../shared/ui';

type App = AccountSchemas['ConnectedApp'];
const date = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
const access = (scopes: readonly string[]) => scopes.includes('resumes:write') ? 'Can read and change your resumes' : 'Can read your resumes';

/** MCP-01 (ADR-056 §3): the AI clients connected through the MCP server. Disconnect revokes the grant and its tokens at once. */
export function ConnectedApps() {
  const [apps, setApps] = useState<App[] | null>(null);
  const [error, setError] = useState('');
  const [status, setStatus] = useState('');
  const [confirm, setConfirm] = useState<App | null>(null);
  const [busy, setBusy] = useState(false);
  const statusRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    let current = true;
    apiRequest('/account/connected-apps').then(value => { if (current) setApps((value as AccountSchemas['ConnectedAppList'] | undefined)?.items ?? []); },
      failure => { if (current) { setApps([]); setError(problemMessage(failure)); } });
    return () => { current = false; };
  }, []);

  async function disconnect(app: App) {
    setBusy(true);
    setError('');
    try {
      await apiResource(`/account/connected-apps/${encodeURIComponent(app.id)}`, { method: 'DELETE' });
      setApps(previous => (previous ?? []).filter(item => item.id !== app.id));
      setStatus(`${app.clientName} was disconnected.`);
      setConfirm(null);
      statusRef.current?.focus();
    } catch (failure) {
      setConfirm(null);
      setError(problemMessage(failure));
    } finally { setBusy(false); }
  }

  return <section aria-labelledby="apps">
    <h2 id="apps" tabIndex={-1}>Connected apps</h2>
    <p>AI apps you allowed to read and change your resumes through Resumiser's connector.</p>
    {error && <StatusNotice error>{error}</StatusNotice>}
    <div ref={statusRef} tabIndex={-1}>{status && <StatusNotice>{status}</StatusNotice>}</div>
    {apps === null && <p role="status">Loading connected apps…</p>}
    {apps?.length === 0 && <p>No apps are connected.</p>}
    {!!apps?.length && <ul className="version-list">
      {apps.map(app => <li key={app.id}>
        <span><strong className="wrap-text">{app.clientName}</strong><small>{app.redirectHost} · {access(app.scopes)} · Connected {date.format(new Date(app.connectedAt))}</small></span>
        <Button variant="secondary" disabled={busy} aria-label={`Disconnect ${app.clientName}`} onClick={() => setConfirm(app)}>Disconnect</Button>
      </li>)}
    </ul>}
    {confirm && <Dialog title={`Disconnect ${confirm.clientName}?`} busy={busy} onClose={() => setConfirm(null)}>
      <p>It can no longer read or change your resumes. You can connect it again later.</p>
      <div className="dialog-actions">
        <Button variant="secondary" data-initial-focus disabled={busy} onClick={() => setConfirm(null)}>Cancel</Button>
        <Button variant="danger" disabled={busy} onClick={() => void disconnect(confirm)}>Disconnect</Button>
      </div>
    </Dialog>}
  </section>;
}
