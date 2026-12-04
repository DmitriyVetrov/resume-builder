import { useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { ApiError, apiResource, problemMessage, type AccountSchemas } from '../../shared/api/client';
import { Badge, Button, LoadingSkeleton, StatusNotice, Surface } from '../../shared/ui';
import { useSession } from '../account/session';
import { navigateTo } from './navigate';

type Request = AccountSchemas['OAuthConsentRequest'];
const FORWARDED = ['client_id', 'redirect_uri', 'scope', 'resource', 'code_challenge', 'code_challenge_method'] as const;
const SCOPE_TEXT: Record<string, string> = { 'resumes:read': 'Read your resumes', 'resumes:write': 'Create and change your resumes' };

/**
 * MCP-01 (ADR-056 §3, DD-MCP-19): the consent page of the OAuth flow. It describes the request the AI client made,
 * records the user's decision, and then continues that same request at `/oauth/authorize`, which the server turns into
 * the redirect to the client. The page never builds a redirect to the client itself.
 */
export function ConsentPage() {
  const location = useLocation();
  const navigate = useNavigate();
  const { refresh } = useSession();
  const query = location.search.replace(/^\?/, '');
  const params = useMemo(() => new URLSearchParams(query), [query]);
  const [request, setRequest] = useState<Request | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const heading = useRef<HTMLHeadingElement>(null);

  useEffect(() => { heading.current?.focus(); }, []);
  useEffect(() => {
    let current = true;
    const login = () => navigate(`/login?returnTo=${encodeURIComponent(`/oauth/consent?${query}`)}`, { replace: true });
    const forwarded = new URLSearchParams();
    for (const name of FORWARDED) forwarded.set(name, params.get(name) ?? '');
    refresh().then(async info => {
      if (!current) return;
      if (!info.authenticated || !info.user) { login(); return; }
      try {
        const value = await apiResource(`/oauth/consent?${forwarded}`);
        if (current) setRequest(value as Request);
      } catch (failure) {
        if (!current) return;
        if (failure instanceof ApiError && failure.status === 401) { login(); return; }
        setError(failure instanceof ApiError && failure.problem?.code === 'oauth_request_invalid'
          ? 'This connection request is not valid. Start again from your AI app.' : problemMessage(failure));
      }
    }, failure => { if (current) setError(problemMessage(failure)); });
    return () => { current = false; };
  }, [refresh, params, query, navigate]);

  async function decide(decision: 'approve' | 'deny') {
    if (!request || busy) return;
    setBusy(true);
    setError('');
    try {
      await apiResource('/oauth/consent', {
        method: 'POST',
        body: JSON.stringify({ clientId: request.clientId, redirectUri: params.get('redirect_uri') ?? '', scope: params.get('scope') ?? '', resource: request.resource, codeChallenge: params.get('code_challenge') ?? '', decision }),
      });
      navigateTo(`/oauth/authorize?${query}`);
    } catch (failure) {
      setBusy(false);
      setError(failure instanceof ApiError && failure.problem?.code === 'email_not_verified'
        ? 'Verify your email address before connecting an app.' : problemMessage(failure));
    }
  }

  return <main id="main-content" className="auth-page">
    <h1 ref={heading} tabIndex={-1}>{request ? `Connect ${request.clientName} to Resumiser` : 'Connect an app'}</h1>
    {error && <StatusNotice error>{error}</StatusNotice>}
    {!request && !error && <LoadingSkeleton label="Loading the request…" />}
    {request && <Surface>
      <p><strong className="wrap-text">{request.clientName}</strong> <Badge>Name not verified</Badge></p>
      <p>After you decide, you return to <strong className="wrap-text">{request.redirectHost}</strong>.</p>
      <p>It asks to:</p>
      <ul>{request.scopes.map(scope => <li key={scope}>{SCOPE_TEXT[scope] ?? scope}</li>)}</ul>
      <p>Your resume content will be shared with {request.clientName} and the AI service it uses.</p>
      <p className="help">You can disconnect it at any time in Account settings.</p>
      <div className="dialog-actions">
        <Button variant="secondary" disabled={busy} onClick={() => void decide('deny')}>Deny</Button>
        <Button disabled={busy} onClick={() => void decide('approve')}>Approve</Button>
      </div>
    </Surface>}
  </main>;
}
