import { api, isAndroidApp } from './api';

export interface HolosSession {
  accessToken: string;
  sub: string;
  username: string;
  isAdmin: boolean;
  role: string;
}

const STORAGE_KEY = 'rv_holos_session_v1';
const OAUTH_STATE_KEY = 'rv_holos_oauth_state';
const OAUTH_VERIFIER_KEY = 'rv_holos_oauth_verifier';

export function readStoredSession(): HolosSession | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as HolosSession;
    return parsed?.accessToken ? parsed : null;
  } catch {
    return null;
  }
}

export function saveStoredSession(session: HolosSession | null): void {
  try {
    if (!session) {
      localStorage.removeItem(STORAGE_KEY);
    } else {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(session));
    }
  } catch {
    // Ignore storage errors inside strict WebViews.
  }
}

function randomBase64Url(bytesLen = 32): string {
  const bytes = new Uint8Array(bytesLen);
  crypto.getRandomValues(bytes);
  let bin = '';
  for (let i = 0; i < bytes.length; i++) {
    bin += String.fromCharCode(bytes[i]);
  }
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

async function sha256Base64Url(input: string): Promise<string> {
  const encoded = new TextEncoder().encode(input);
  const digest = await crypto.subtle.digest('SHA-256', encoded);
  const bytes = new Uint8Array(digest);
  let bin = '';
  for (let i = 0; i < bytes.length; i++) {
    bin += String.fromCharCode(bytes[i]);
  }
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

export async function startHolosLogin(): Promise<void> {
  if (isAndroidApp() && window.RuneterraVaultAndroid?.startHolosLogin) {
    window.RuneterraVaultAndroid.startHolosLogin();
    return;
  }

  const ver = await api.version();
  const clientId = ver.clientId || 'hls_app_85adf41613cc5860';
  const holosOrigin = (ver.holosOrigin || 'https://holos.lmliheng.work').replace(/\/+$/, '');
  const redirectUri = `${window.location.origin}/oauth/callback`;
  const state = randomBase64Url(16);
  const verifier = randomBase64Url(32);
  const challenge = await sha256Base64Url(verifier);

  sessionStorage.setItem(OAUTH_STATE_KEY, state);
  sessionStorage.setItem(OAUTH_VERIFIER_KEY, verifier);
  localStorage.setItem(OAUTH_STATE_KEY, state);
  localStorage.setItem(OAUTH_VERIFIER_KEY, verifier);

  const authUrl = new URL(`${holosOrigin}/oauth/authorize`);
  authUrl.searchParams.set('client_id', clientId);
  authUrl.searchParams.set('redirect_uri', redirectUri);
  authUrl.searchParams.set('response_type', 'code');
  authUrl.searchParams.set('scope', 'openid profile');
  authUrl.searchParams.set('state', state);
  authUrl.searchParams.set('code_challenge', challenge);
  authUrl.searchParams.set('code_challenge_method', 'S256');

  window.location.href = authUrl.toString();
}

export async function finishHolosCallbackIfPresent(): Promise<HolosSession | null> {
  if (typeof window === 'undefined') return null;
  if (!window.location.pathname.endsWith('/oauth/callback')) return null;

  const params = new URLSearchParams(window.location.search);
  const code = params.get('code');
  const state = params.get('state');
  const error = params.get('error');

  const expectedState =
    sessionStorage.getItem(OAUTH_STATE_KEY) || localStorage.getItem(OAUTH_STATE_KEY) || '';
  const verifier =
    sessionStorage.getItem(OAUTH_VERIFIER_KEY) || localStorage.getItem(OAUTH_VERIFIER_KEY) || '';

  sessionStorage.removeItem(OAUTH_STATE_KEY);
  sessionStorage.removeItem(OAUTH_VERIFIER_KEY);
  localStorage.removeItem(OAUTH_STATE_KEY);
  localStorage.removeItem(OAUTH_VERIFIER_KEY);

  window.history.replaceState({}, document.title, '/');

  if (error || !code || !verifier || (expectedState && state !== expectedState)) {
    throw new Error(params.get('error_description') || error || 'Holos 登录验证状态失效');
  }

  const ver = await api.version();
  const clientId = ver.clientId || 'hls_app_85adf41613cc5860';
  const holosOrigin = (ver.holosOrigin || 'https://holos.lmliheng.work').replace(/\/+$/, '');
  const redirectUri = `${window.location.origin}/oauth/callback`;

  const body = new URLSearchParams({
    grant_type: 'authorization_code',
    client_id: clientId,
    code,
    redirect_uri: redirectUri,
    code_verifier: verifier,
  });

  const resp = await fetch(`${holosOrigin}/oauth/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: body.toString(),
  });

  if (!resp.ok) {
    throw new Error(`Holos 令牌交换失败 (${resp.status})`);
  }
  const tok = (await resp.json()) as { access_token?: string };
  if (!tok.access_token) {
    throw new Error('Holos 未返回有效令牌');
  }

  const me = await api.authMe(tok.access_token);
  const session: HolosSession = {
    accessToken: tok.access_token,
    sub: me.sub,
    username: me.username,
    isAdmin: me.isAdmin,
    role: me.role,
  };
  saveStoredSession(session);
  return session;
}
