import type {
  AuthMeResponse,
  ChampionQuoteRecord,
  EsportsClubDetailResponse,
  EsportsClubSummary,
  EsportsOverviewResponse,
  EsportsPlayerDetailResponse,
  EsportsPlayerSummary,
  EsportsTftOverviewResponse,
  EsportsTournamentDetailResponse,
  MediaPrepareResponse,
  MediaVideoEntry,
  MetaBootstrapResponse,
  MetaChampionAnalyticsResponse,
  MetaMayhemAugmentItem,
  MetaProAccountPreset,
  MetaSummonerProfileResponse,
  MetaTftBootstrapResponse,
  MetaTierListResponse,
  MixerCatalogResponse,
  QuotesListResponse,
  ToolDescriptor,
  VersionInfo,
} from './types';

declare global {
  interface Window {
    RuneterraVaultAndroid?: {
      startHolosLogin?: () => void;
      openExternalUrl?: (url: string) => void;
      isNativeAndroid?: () => boolean;
    };
  }
}

export function isAndroidApp(): boolean {
  if (typeof window === 'undefined') return false;
  return Boolean(
    window.RuneterraVaultAndroid ||
      window.location.hostname === 'app.runeterravault.local',
  );
}

export const API_BASE =
  typeof window !== 'undefined' && isAndroidApp()
    ? 'https://runeterravault.lmliheng.work'
    : '';

export function assetUrl(path?: string | null): string {
  if (!path) return '';
  if (path.startsWith('http://') || path.startsWith('https://') || path.startsWith('data:')) {
    return path;
  }
  const normalized = path.startsWith('/') ? path : `/${path}`;
  if (isAndroidApp()) {
    return `${API_BASE}${normalized}`;
  }
  return normalized;
}

const memCache = new Map<string, { exp: number; data: unknown }>();

export async function apiFetch<T>(
  path: string,
  opts?: RequestInit & { token?: string; cacheTtlMs?: number },
): Promise<T> {
  const url = `${API_BASE}${path.startsWith('/') ? path : `/${path}`}`;
  const method = (opts?.method || 'GET').toUpperCase();
  const ttl = opts?.cacheTtlMs ?? 0;

  if (method === 'GET' && ttl > 0 && !opts?.token) {
    const hit = memCache.get(url);
    if (hit && hit.exp > Date.now()) {
      return hit.data as T;
    }
  }

  const headers = new Headers(opts?.headers || {});
  if (opts?.token) {
    headers.set('Authorization', `Bearer ${opts.token}`);
  }
  if (opts?.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  const resp = await fetch(url, {
    ...opts,
    headers,
  });

  if (!resp.ok) {
    let msg = `请求失败 (${resp.status})`;
    try {
      const payload = (await resp.json()) as { error?: string; message?: string };
      if (payload.error) msg = payload.error;
      else if (payload.message) msg = payload.message;
    } catch {
      const txt = await resp.text().catch(() => '');
      if (txt) msg = txt.slice(0, 140);
    }
    throw new Error(msg);
  }

  const json = (await resp.json()) as T;
  if (method === 'GET' && ttl > 0 && !opts?.token) {
    memCache.set(url, { exp: Date.now() + ttl, data: json });
  }
  return json;
}

export const api = {
  version: () => apiFetch<VersionInfo>('/api/v1/version', { cacheTtlMs: 60_000 }),
  authMe: (token: string) => apiFetch<AuthMeResponse>('/api/v1/auth/me', { token }),

  // Meta
  metaBootstrap: () =>
    apiFetch<MetaBootstrapResponse>('/api/v1/meta/bootstrap', { cacheTtlMs: 60_000 }),
  metaTierlist: (region: string, mode: string, tier: string, position: string) =>
    apiFetch<MetaTierListResponse>(
      `/api/v1/meta/tierlist?region=${encodeURIComponent(region)}&mode=${encodeURIComponent(mode)}&tier=${encodeURIComponent(tier)}&position=${encodeURIComponent(position)}`,
      { cacheTtlMs: 45_000 },
    ),
  metaChampion: (
    idOrKey: string,
    region: string,
    mode: string,
    tier: string,
    position: string,
  ) =>
    apiFetch<MetaChampionAnalyticsResponse>(
      `/api/v1/meta/champion?id=${encodeURIComponent(idOrKey)}&region=${encodeURIComponent(region)}&mode=${encodeURIComponent(mode)}&tier=${encodeURIComponent(tier)}&position=${encodeURIComponent(position)}`,
      { cacheTtlMs: 45_000 },
    ),
  metaAugments: () =>
    apiFetch<{ patch: string; total: number; items: MetaMayhemAugmentItem[] }>(
      '/api/v1/meta/augments',
      { cacheTtlMs: 60_000 },
    ),
  metaProAccounts: () =>
    apiFetch<{ items: MetaProAccountPreset[] }>('/api/v1/meta/pro-accounts', {
      cacheTtlMs: 60_000,
    }),
  metaSummoner: (region: string, riotId: string) =>
    apiFetch<MetaSummonerProfileResponse>(
      `/api/v1/meta/summoner?region=${encodeURIComponent(region)}&riot_id=${encodeURIComponent(riotId)}`,
    ),
  metaMatchDetail: (region: string, gameId: string, createdAt: string, riotId: string) =>
    apiFetch<{ participants?: MetaSummonerProfileResponse['recent_matches'][number]['participants'] }>(
      `/api/v1/meta/match?region=${encodeURIComponent(region)}&game_id=${encodeURIComponent(gameId)}&created_at=${encodeURIComponent(createdAt)}&riot_id=${encodeURIComponent(riotId)}`,
      { cacheTtlMs: 30_000 },
    ),
  metaTftBootstrap: () =>
    apiFetch<MetaTftBootstrapResponse>('/api/v1/meta/tft/bootstrap', {
      cacheTtlMs: 60_000,
    }),

  // Esports
  esportsOverview: () =>
    apiFetch<EsportsOverviewResponse>('/api/v1/esports/overview', { cacheTtlMs: 60_000 }),
  esportsTournament: (page: string) =>
    apiFetch<EsportsTournamentDetailResponse>(
      `/api/v1/esports/tournament?page=${encodeURIComponent(page)}`,
      { cacheTtlMs: 60_000 },
    ),
  esportsPlayers: (q: string, region: string, role: string, limit = 60, offset = 0) =>
    apiFetch<{ items: EsportsPlayerSummary[]; total: number }>(
      `/api/v1/esports/players?q=${encodeURIComponent(q)}&region=${encodeURIComponent(region)}&role=${encodeURIComponent(role)}&limit=${limit}&offset=${offset}`,
    ),
  esportsPlayerDetail: (id: string) =>
    apiFetch<EsportsPlayerDetailResponse>(
      `/api/v1/esports/player?id=${encodeURIComponent(id)}`,
      { cacheTtlMs: 60_000 },
    ),
  esportsTeams: () =>
    apiFetch<{ items: EsportsClubSummary[]; region_facets: string[] }>(
      '/api/v1/esports/teams',
      { cacheTtlMs: 60_000 },
    ),
  esportsTeamDetail: (id: string) =>
    apiFetch<EsportsClubDetailResponse>(
      `/api/v1/esports/team?id=${encodeURIComponent(id)}`,
      { cacheTtlMs: 60_000 },
    ),
  esportsTftOverview: () =>
    apiFetch<EsportsTftOverviewResponse>('/api/v1/esports/tft/overview', {
      cacheTtlMs: 60_000,
    }),

  // Media
  mediaVideos: () =>
    apiFetch<{ total: number; items: MediaVideoEntry[] }>('/api/v1/media/videos', {
      cacheTtlMs: 60_000,
    }),
  mediaPrepare: (id: string, clientId: string) =>
    apiFetch<MediaPrepareResponse>(`/api/v1/media/videos/${encodeURIComponent(id)}/prepare`, {
      method: 'POST',
      body: JSON.stringify({ client_id: clientId }),
    }),
  mediaStatus: (id: string) =>
    apiFetch<MediaPrepareResponse>(`/api/v1/media/videos/${encodeURIComponent(id)}/status`),
  mediaHeartbeat: (id: string, clientId: string) =>
    apiFetch<{ ok: boolean }>(`/api/v1/media/videos/${encodeURIComponent(id)}/heartbeat`, {
      method: 'POST',
      body: JSON.stringify({ client_id: clientId }),
    }),
  mediaClose: (id: string, clientId: string) =>
    apiFetch<{ ok: boolean }>(`/api/v1/media/videos/${encodeURIComponent(id)}/close`, {
      method: 'POST',
      body: JSON.stringify({ client_id: clientId }),
    }),

  // Tools
  toolsList: () =>
    apiFetch<{ ok: boolean; tools: ToolDescriptor[] }>('/api/v1/tools/list', {
      cacheTtlMs: 60_000,
    }),
  mixerCatalog: () =>
    apiFetch<MixerCatalogResponse>('/api/v1/tools/mixer/catalog', {
      cacheTtlMs: 120_000,
    }),
  quotesList: (token?: string) =>
    apiFetch<QuotesListResponse>('/api/v1/tools/quotes', { token }),
  quoteCreate: (
    payload: {
      championId: string;
      championAlias?: string;
      championName?: string;
      category: string;
      audioKind: string;
      text: string;
    },
    token: string,
  ) =>
    apiFetch<{ ok: boolean; item: ChampionQuoteRecord }>('/api/v1/tools/quotes', {
      method: 'POST',
      token,
      body: JSON.stringify(payload),
    }),
  quoteUpdate: (
    id: string,
    payload: {
      championId?: string;
      championAlias?: string;
      championName?: string;
      category: string;
      audioKind: string;
      text: string;
    },
    token: string,
  ) =>
    apiFetch<{ ok: boolean; item: ChampionQuoteRecord }>(
      `/api/v1/tools/quotes/${encodeURIComponent(id)}`,
      {
        method: 'PUT',
        token,
        body: JSON.stringify(payload),
      },
    ),
  quoteDelete: (id: string, token: string) =>
    apiFetch<{ ok: boolean }>(`/api/v1/tools/quotes/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      token,
    }),
};
