import React, { useEffect, useMemo, useState } from 'react';
import { Award, ChevronDown, ChevronUp, ExternalLink, Search, Shield, Sparkles, Swords, Users, X } from 'lucide-react';
import { api, assetUrl } from '../api';
import type {
  MetaBootstrapResponse,
  MetaChampionAnalyticsResponse,
  MetaMayhemAugmentItem,
  MetaProAccountPreset,
  MetaSummonerProfileResponse,
  MetaTftBootstrapResponse,
  MetaTierListResponse,
} from '../types';

export interface MetaNavigationRequest {
  game?: 'lol' | 'tft';
  lolTab?: 'tierlist' | 'augments' | 'summoner';
  championKey?: string;
  summonerRegion?: string;
  summonerRiotId?: string;
  nonce: number;
}

interface MetaViewProps {
  navRequest: MetaNavigationRequest | null;
}

function num(v?: number | null): number {
  return typeof v === 'number' && Number.isFinite(v) ? v : 0;
}

function tierBadgeClass(label?: string, tierNum?: number): string {
  const t = (label || '').toUpperCase();
  if (t.includes('OP') || t === 'S' || tierNum === 0) return 'tier-badge tier-op';
  if (t === '1' || t === 'A' || tierNum === 1) return 'tier-badge tier-1';
  if (t === '2' || t === 'B' || tierNum === 2) return 'tier-badge tier-2';
  return 'tier-badge tier-3';
}

function stripHtmlTags(raw?: string): string {
  if (!raw) return '';
  return raw.replace(/<br\s*\/?>/gi, ' ').replace(/<[^>]+>/g, '').trim();
}

function formatStat(base: number, perLvl: number, lvl: number): string {
  if (lvl <= 1) return num(base).toFixed(1).replace(/\.0$/, '');
  const n = Math.min(18, Math.max(1, lvl)) - 1;
  const val = base + perLvl * n * (0.7025 + 0.0175 * n);
  return num(val).toFixed(1).replace(/\.0$/, '');
}

function isChinaRegionKey(key: string): boolean {
  const k = key.toLowerCase();
  return k.startsWith('cn') || k.includes('tencent') || k === 'china';
}

export const MetaView: React.FC<MetaViewProps> = ({ navRequest }) => {
  const [game, setGame] = useState<'lol' | 'tft'>('lol');
  const [lolTab, setLolTab] = useState<'tierlist' | 'augments' | 'summoner'>('tierlist');
  const [tftTab, setTftTab] = useState<'decks' | 'champions' | 'augments'>('decks');

  const [bootstrap, setBootstrap] = useState<MetaBootstrapResponse | null>(null);
  const [tierlist, setTierlist] = useState<MetaTierListResponse | null>(null);
  const [region, setRegion] = useState('kr');
  const [mode, setMode] = useState('ranked');
  const [tierFilter, setTierFilter] = useState('emerald_plus');
  const [position, setPosition] = useState('all');
  const [champSearch, setChampSearch] = useState('');
  const [loadingTier, setLoadingTier] = useState(false);

  // Champion Dossier Modal
  const [activeChamp, setActiveChamp] = useState<MetaChampionAnalyticsResponse | null>(null);
  const [champLoading, setChampLoading] = useState(false);
  const [champModalTab, setChampModalTab] = useState<'build' | 'skills' | 'matchups' | 'compare'>('build');
  const [statLevel, setStatLevel] = useState(1);

  // Mayhem Augments
  const [augments, setAugments] = useState<MetaMayhemAugmentItem[]>([]);
  const [augLoading, setAugLoading] = useState(false);
  const [augQuery, setAugQuery] = useState('');
  const [augRarity, setAugRarity] = useState<number>(0);

  // International Summoner Lookup (Strict No-CN on Mobile/Web)
  const [proAccounts, setProAccounts] = useState<MetaProAccountPreset[]>([]);
  const [sumRegion, setSumRegion] = useState('kr');
  const [sumRiotId, setSumRiotId] = useState('Hide on bush#KR1');
  const [sumProfile, setSumProfile] = useState<MetaSummonerProfileResponse | null>(null);
  const [sumLoading, setSumLoading] = useState(false);
  const [sumError, setSumError] = useState('');
  const [expandedMatchId, setExpandedMatchId] = useState<string | null>(null);
  const [matchParticipants, setMatchParticipants] = useState<Record<string, MetaSummonerProfileResponse['recent_matches'][number]['participants']>>({});

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setActiveChamp(null);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  // TFT
  const [tftData, setTftData] = useState<MetaTftBootstrapResponse | null>(null);
  const [tftLoading, setTftLoading] = useState(false);

  useEffect(() => {
    let alive = true;
    api
      .metaBootstrap()
      .then((res) => {
        if (!alive) return;
        setBootstrap(res);
        if (res.default_tier_list) {
          setTierlist(res.default_tier_list);
        }
      })
      .catch(() => undefined);

    api
      .metaProAccounts()
      .then((res) => {
        if (!alive) return;
        setProAccounts((res.items || []).filter((p) => !isChinaRegionKey(p.region)));
      })
      .catch(() => undefined);

    return () => {
      alive = false;
    };
  }, []);

  useEffect(() => {
    if (!bootstrap) return;
    let alive = true;
    setLoadingTier(true);
    api
      .metaTierlist(region, mode, tierFilter, position)
      .then((res) => {
        if (alive) setTierlist(res);
      })
      .catch(() => undefined)
      .finally(() => {
        if (alive) setLoadingTier(false);
      });
    return () => {
      alive = false;
    };
  }, [region, mode, tierFilter, position, bootstrap]);

  useEffect(() => {
    if (lolTab === 'augments' && augments.length === 0 && !augLoading) {
      setAugLoading(true);
      api
        .metaAugments()
        .then((res) => setAugments(res.items || []))
        .catch(() => undefined)
        .finally(() => setAugLoading(false));
    }
  }, [lolTab, augments.length, augLoading]);

  useEffect(() => {
    if (game === 'tft' && !tftData && !tftLoading) {
      setTftLoading(true);
      api
        .metaTftBootstrap()
        .then((res) => setTftData(res))
        .catch(() => undefined)
        .finally(() => setTftLoading(false));
    }
  }, [game, tftData, tftLoading]);

  const openChampion = async (keyOrId: string) => {
    if (!keyOrId) return;
    setChampLoading(true);
    setChampModalTab('build');
    setStatLevel(1);
    try {
      const detail = await api.metaChampion(keyOrId, region, mode, tierFilter, position);
      setActiveChamp(detail);
    } catch {
      // ignore failed open
    } finally {
      setChampLoading(false);
    }
  };

  const runSummonerLookup = async (reg: string, riotId: string) => {
    const cleanRegion = isChinaRegionKey(reg) ? 'kr' : reg;
    const cleanId = riotId.trim();
    if (!cleanId) return;
    setSumRegion(cleanRegion);
    setSumRiotId(cleanId);
    setSumLoading(true);
    setSumError('');
    setExpandedMatchId(null);
    try {
      const profile = await api.metaSummoner(cleanRegion, cleanId);
      setSumProfile(profile);
    } catch (e) {
      setSumError(e instanceof Error ? e.message : '战绩查询失败');
      setSumProfile(null);
    } finally {
      setSumLoading(false);
    }
  };

  // Cross-module linkage from Esports -> Data
  useEffect(() => {
    if (!navRequest) return;
    if (navRequest.game) setGame(navRequest.game);
    if (navRequest.lolTab) setLolTab(navRequest.lolTab);
    if (navRequest.championKey) {
      setGame('lol');
      setLolTab('tierlist');
      void openChampion(navRequest.championKey);
    }
    if (navRequest.summonerRiotId) {
      setGame('lol');
      setLolTab('summoner');
      void runSummonerLookup(navRequest.summonerRegion || 'kr', navRequest.summonerRiotId);
    }
  }, [navRequest]);

  const filteredTierlist = useMemo(() => {
    const items = tierlist?.items || [];
    const q = champSearch.trim().toLowerCase();
    if (!q) return items;
    return items.filter(
      (i) =>
        i.name_zh.toLowerCase().includes(q) ||
        i.title_zh.toLowerCase().includes(q) ||
        i.key.toLowerCase().includes(q),
    );
  }, [tierlist, champSearch]);

  const overseasRegions = useMemo(() => {
    const raw = bootstrap?.regions || [
      { key: 'kr', label: '韩服 KR' },
      { key: 'euw', label: '欧西 EUW' },
      { key: 'na', label: '北美 NA' },
      { key: 'tw', label: '台服 TW2' },
      { key: 'jp', label: '日服 JP1' },
    ];
    return raw.filter((r) => !isChinaRegionKey(r.key));
  }, [bootstrap]);

  const filteredAugments = useMemo(() => {
    const q = augQuery.trim().toLowerCase();
    return augments.filter((a) => {
      if (augRarity === 8 && a.rarity !== 8 && !a.rarity_label?.includes('棱彩')) return false;
      if (augRarity === 4 && a.rarity !== 4 && !a.rarity_label?.includes('黄金')) return false;
      if (augRarity === 1 && a.rarity !== 1 && !a.rarity_label?.includes('白银')) return false;
      if (!q) return true;
      return a.name.toLowerCase().includes(q) || stripHtmlTags(a.description).toLowerCase().includes(q);
    });
  }, [augments, augQuery, augRarity]);

  return (
    <div>
      <div className="page-header">
        <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <h1 className="page-title">符文数据中心</h1>
          {bootstrap?.patch && <span className="pill accent tabular">版本 {bootstrap.patch}</span>}
        </div>
        <div className="segmented">
          <button
            type="button"
            className={`seg-btn ${game === 'lol' ? 'active' : ''}`}
            onClick={() => setGame('lol')}
          >
            英雄联盟 LoL
          </button>
          <button
            type="button"
            className={`seg-btn ${game === 'tft' ? 'active' : ''}`}
            onClick={() => setGame('tft')}
          >
            云顶之弈 TFT
          </button>
        </div>
      </div>

      {game === 'lol' ? (
        <>
          <div className="filter-bar">
            <div className="segmented">
              <button
                type="button"
                className={`seg-btn ${lolTab === 'tierlist' ? 'active' : ''}`}
                onClick={() => setLolTab('tierlist')}
              >
                全服梯度与百科
              </button>
              <button
                type="button"
                className={`seg-btn ${lolTab === 'augments' ? 'active' : ''}`}
                onClick={() => setLolTab('augments')}
              >
                海克斯大乱斗强化
              </button>
              <button
                type="button"
                className={`seg-btn ${lolTab === 'summoner' ? 'active' : ''}`}
                onClick={() => setLolTab('summoner')}
              >
                外服战绩速查
              </button>
            </div>
          </div>

          {lolTab === 'tierlist' && (
            <>
              <div className="hx-card" style={{ padding: '14px 16px', marginBottom: 14 }}>
                <div className="filter-bar" style={{ marginBottom: 0 }}>
                  <select
                    className="hx-select"
                    value={region}
                    onChange={(e) => setRegion(e.target.value)}
                    aria-label="服务器"
                  >
                    {(bootstrap?.regions || [{ key: 'kr', label: '韩服 KR' }]).map((r) => (
                      <option key={r.key} value={r.key}>
                        {r.label}
                      </option>
                    ))}
                  </select>
                  <select
                    className="hx-select"
                    value={mode}
                    onChange={(e) => setMode(e.target.value)}
                    aria-label="模式"
                  >
                    {(bootstrap?.modes || [{ key: 'ranked', label: '单双排位' }]).map((m) => (
                      <option key={m.key} value={m.key}>
                        {m.label}
                      </option>
                    ))}
                  </select>
                  <select
                    className="hx-select"
                    value={tierFilter}
                    onChange={(e) => setTierFilter(e.target.value)}
                    aria-label="分段"
                  >
                    {(bootstrap?.tiers || [{ key: 'emerald_plus', label: '翡翠以上' }]).map((t) => (
                      <option key={t.key} value={t.key}>
                        {t.label}
                      </option>
                    ))}
                  </select>
                  {mode === 'ranked' && (
                    <select
                      className="hx-select"
                      value={position}
                      onChange={(e) => setPosition(e.target.value)}
                      aria-label="分路"
                    >
                      {(bootstrap?.positions || [{ key: 'all', label: '全部位置' }]).map((p) => (
                        <option key={p.key} value={p.key}>
                          {p.label}
                        </option>
                      ))}
                    </select>
                  )}
                  <div style={{ position: 'relative', flex: '1 1 200px' }}>
                    <Search
                      size={15}
                      style={{ position: 'absolute', left: 10, top: 10, color: 'var(--text-muted)' }}
                    />
                    <input
                      className="hx-input"
                      style={{ width: '100%', paddingLeft: 32 }}
                      placeholder="搜索英雄名称 / 称号..."
                      value={champSearch}
                      onChange={(e) => setChampSearch(e.target.value)}
                    />
                  </div>
                </div>
              </div>

              {loadingTier && !tierlist ? (
                <div className="skeleton-box" style={{ height: 320 }} />
              ) : (
                <div className="table-wrap">
                  <table className="hx-table">
                    <thead>
                      <tr>
                        <th>#</th>
                        <th>英雄</th>
                        <th>分路</th>
                        <th>层级</th>
                        <th>胜率</th>
                        <th>选取率</th>
                        <th>禁用率</th>
                        <th>KDA</th>
                        <th>克制对手</th>
                      </tr>
                    </thead>
                    <tbody>
                      {filteredTierlist.slice(0, 140).map((row, idx) => (
                        <tr
                          key={`${row.champion_id}-${row.position}-${idx}`}
                          className="clickable"
                          onClick={() => openChampion(row.key || String(row.champion_id))}
                        >
                          <td className="tabular" style={{ fontWeight: 700, color: 'var(--text-secondary)' }}>
                            {row.rank || idx + 1}
                          </td>
                          <td>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                              <img
                                src={assetUrl(row.icon_url)}
                                alt={row.name_zh}
                                style={{ width: 34, height: 34, borderRadius: 8, flexShrink: 0 }}
                                loading="lazy"
                              />
                              <div>
                                <div style={{ fontWeight: 700 }}>{row.name_zh}</div>
                                <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>{row.title_zh}</div>
                              </div>
                            </div>
                          </td>
                          <td>
                            <span className="pill">{row.position_zh || '全分路'}</span>
                          </td>
                          <td>
                            <span className={tierBadgeClass(row.tier_label, row.tier)}>
                              {row.tier_label || `T${row.tier}`}
                            </span>
                          </td>
                          <td
                            className="tabular"
                            style={{
                              fontWeight: 700,
                              color: row.win_rate >= 51 ? 'var(--win)' : row.win_rate <= 48.5 ? 'var(--danger)' : 'var(--text-primary)',
                            }}
                          >
                            {num(row.win_rate).toFixed(2)}%
                          </td>
                          <td className="tabular">{num(row.pick_rate).toFixed(2)}%</td>
                          <td className="tabular">{num(row.ban_rate).toFixed(2)}%</td>
                          <td className="tabular">{num(row.kda).toFixed(2)}</td>
                          <td>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                              {(row.counters || []).slice(0, 3).map((c) => (
                                <img
                                  key={c.key}
                                  src={assetUrl(c.icon_url)}
                                  title={`${c.name_zh} (${num(c.win_rate).toFixed(1)}%)`}
                                  alt={c.name_zh}
                                  style={{ width: 24, height: 24, borderRadius: 6 }}
                                  loading="lazy"
                                />
                              ))}
                            </div>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </>
          )}

          {lolTab === 'augments' && (
            <>
              <div className="hx-card" style={{ padding: '14px 16px', marginBottom: 14 }}>
                <div className="filter-bar" style={{ marginBottom: 0 }}>
                  <div className="segmented">
                    {[
                      { k: 0, label: '全部品质' },
                      { k: 8, label: '棱彩' },
                      { k: 4, label: '黄金' },
                      { k: 1, label: '白银' },
                    ].map((r) => (
                      <button
                        key={r.k}
                        type="button"
                        className={`seg-btn ${augRarity === r.k ? 'active' : ''}`}
                        onClick={() => setAugRarity(r.k)}
                      >
                        {r.label}
                      </button>
                    ))}
                  </div>
                  <div style={{ position: 'relative', flex: '1 1 220px' }}>
                    <Search
                      size={15}
                      style={{ position: 'absolute', left: 10, top: 10, color: 'var(--text-muted)' }}
                    />
                    <input
                      className="hx-input"
                      style={{ width: '100%', paddingLeft: 32 }}
                      placeholder="搜索海克斯强化效果或名称..."
                      value={augQuery}
                      onChange={(e) => setAugQuery(e.target.value)}
                    />
                  </div>
                </div>
              </div>

              {augLoading ? (
                <div className="cards-grid-3">
                  {[1, 2, 3, 4, 5, 6].map((n) => (
                    <div key={n} className="skeleton-box" style={{ height: 150 }} />
                  ))}
                </div>
              ) : (
                <div className="cards-grid-3">
                  {filteredAugments.slice(0, 300).map((aug) => (
                    <div key={aug.id} className="hx-card" style={{ padding: 14, display: 'flex', flexDirection: 'column', gap: 10 }}>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                        <img
                          src={assetUrl(aug.icon_url)}
                          alt={aug.name}
                          style={{ width: 42, height: 42, borderRadius: 10, background: '#040c16', flexShrink: 0 }}
                          loading="lazy"
                        />
                        <div style={{ flex: 1 }}>
                          <div style={{ fontWeight: 700, fontSize: 14 }}>{aug.name}</div>
                          <div style={{ display: 'flex', gap: 6, marginTop: 4, flexWrap: 'wrap' }}>
                            <span className="pill accent">{aug.rarity_label}</span>
                            <span className={tierBadgeClass(aug.tier_label)}>{aug.tier_label}</span>
                            <span className="pill win tabular">胜率 {num(aug.est_win_rate).toFixed(1)}%</span>
                            <span className="pill tabular">选取 {num(aug.pick_rate).toFixed(1)}%</span>
                          </div>
                        </div>
                      </div>
                      <div style={{ fontSize: 12, color: 'var(--text-secondary)', lineHeight: 1.55 }}>
                        {stripHtmlTags(aug.description)}
                      </div>
                      {aug.champions && aug.champions.length > 0 && (
                        <div style={{ display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap', paddingTop: 6, borderTop: '1px solid var(--border-subtle)' }}>
                          <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>适配英雄:</span>
                          {aug.champions.slice(0, 5).map((ch) => (
                            <button
                              key={ch.key}
                              type="button"
                              onClick={() => openChampion(ch.key)}
                              style={{ border: 'none', background: 'transparent', padding: 0 }}
                              title={`${ch.name_zh} · 胜率 ${num(ch.est_win_rate).toFixed(1)}%`}
                            >
                              <img
                                src={assetUrl(ch.icon_url)}
                                alt={ch.name_zh}
                                style={{ width: 26, height: 26, borderRadius: 6 }}
                                loading="lazy"
                              />
                            </button>
                          ))}
                        </div>
                      )}
                    </div>
                  ))}
                </div>
              )}
            </>
          )}

          {lolTab === 'summoner' && (
            <>
              <div className="hx-card" style={{ padding: 16, marginBottom: 14 }}>
                <form
                  onSubmit={(e) => {
                    e.preventDefault();
                    void runSummonerLookup(sumRegion, sumRiotId);
                  }}
                  style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center' }}
                >
                  <select
                    className="hx-select"
                    value={sumRegion}
                    onChange={(e) => setSumRegion(e.target.value)}
                    aria-label="外服大区"
                  >
                    {overseasRegions.map((r) => (
                      <option key={r.key} value={r.key}>
                        {r.label}
                      </option>
                    ))}
                  </select>
                  <input
                    className="hx-input"
                    style={{ flex: '1 1 210px' }}
                    value={sumRiotId}
                    onChange={(e) => setSumRiotId(e.target.value)}
                    placeholder="输入 Riot ID (例如 Hide on bush#KR1)"
                  />
                  <select
                    className="hx-select"
                    value=""
                    onChange={(e) => {
                      const val = e.target.value;
                      if (!val) return;
                      const chosen = proAccounts.find((p) => `${p.region}|${p.riot_id}` === val);
                      if (chosen) void runSummonerLookup(chosen.region, chosen.riot_id);
                    }}
                    aria-label="职业选手外服账号速查"
                  >
                    <option value="">职业选手外服号速查 ({proAccounts.length})</option>
                    {proAccounts.map((p) => (
                      <option key={`${p.region}-${p.riot_id}`} value={`${p.region}|${p.riot_id}`}>
                        {p.team ? `[${p.team}] ` : ''}{p.player} · {p.riot_id} ({p.region_zh})
                      </option>
                    ))}
                  </select>
                  <button type="submit" className="btn-primary" disabled={sumLoading}>
                    <Search size={15} />
                    {sumLoading ? '查询中...' : '查询外服战绩'}
                  </button>
                </form>
                {sumError && (
                  <div style={{ marginTop: 10, color: 'var(--danger)', fontSize: 13 }}>{sumError}</div>
                )}
              </div>

              {sumProfile && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
                  <div className="hx-card" style={{ padding: 16, display: 'flex', flexWrap: 'wrap', gap: 16, alignItems: 'center', justifyContent: 'space-between' }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
                      <img
                        src={assetUrl(sumProfile.profile_icon_url)}
                        alt={sumProfile.riot_id}
                        style={{ width: 64, height: 64, borderRadius: 14, border: '1px solid var(--border-accent)' }}
                      />
                      <div>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                          <span style={{ fontFamily: 'var(--font-display)', fontSize: 20, fontWeight: 700 }}>
                            {sumProfile.riot_id}
                          </span>
                          <span className="pill accent">{sumProfile.region_zh}</span>
                          {sumProfile.pro_nickname && (
                            <span className="pill win">
                              {sumProfile.pro_team} · {sumProfile.pro_nickname}
                            </span>
                          )}
                        </div>
                        <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 4 }}>
                          Lv.{sumProfile.level} · 估算隐藏分 <strong style={{ color: 'var(--accent)' }}>{sumProfile.estimated_mmr}</strong> ({sumProfile.mmr_grade})
                        </div>
                      </div>
                    </div>

                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 14 }}>
                      <div className="hx-card-alt" style={{ padding: '8px 14px', textAlign: 'center' }}>
                        <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>近期胜率</div>
                        <div className="tabular" style={{ fontSize: 18, fontWeight: 700, color: 'var(--accent)' }}>
                          {num(sumProfile.recent_win_rate).toFixed(1)}%
                        </div>
                      </div>
                      <div className="hx-card-alt" style={{ padding: '8px 14px', textAlign: 'center' }}>
                        <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>OP 评分</div>
                        <div className="tabular" style={{ fontSize: 18, fontWeight: 700 }}>
                          {num(sumProfile.avg_op_score).toFixed(1)}
                        </div>
                      </div>
                      <div className="hx-card-alt" style={{ padding: '8px 14px', textAlign: 'center' }}>
                        <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>场均 KDA</div>
                        <div className="tabular" style={{ fontSize: 18, fontWeight: 700 }}>
                          {num(sumProfile.avg_kda_ratio).toFixed(2)}
                        </div>
                      </div>
                    </div>
                  </div>

                  {sumProfile.ranks && sumProfile.ranks.length > 0 && (
                    <div className="cards-grid-2">
                      {sumProfile.ranks.map((rk, i) => (
                        <div key={i} className="hx-card" style={{ padding: 14, display: 'flex', alignItems: 'center', gap: 12 }}>
                          {rk.tier_icon_url && (
                            <img src={assetUrl(rk.tier_icon_url)} alt={rk.tier} style={{ width: 46, height: 46 }} />
                          )}
                          <div>
                            <div style={{ fontSize: 12, color: 'var(--text-muted)' }}>{rk.queue_type}</div>
                            <div style={{ fontWeight: 700, fontSize: 15 }}>
                              {rk.tier} {rk.division} · <span className="tabular">{rk.lp} LP</span>
                            </div>
                            <div className="tabular" style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                              {rk.wins}胜 {rk.losses}负 ({num(rk.win_rate).toFixed(1)}%)
                            </div>
                          </div>
                        </div>
                      ))}
                    </div>
                  )}

                  <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                    {sumProfile.recent_matches.map((m) => {
                      const f = m.focus;
                      const win = m.result === 'WIN' || m.result === '胜利';
                      const expanded = expandedMatchId === m.game_id;
                      const participants = m.participants && m.participants.length > 0 ? m.participants : matchParticipants[m.game_id] || [];
                      return (
                        <div key={m.game_id} className="hx-card" style={{ padding: 12 }}>
                          <div
                            style={{ display: 'flex', flexWrap: 'wrap', gap: 12, alignItems: 'center', justifyContent: 'space-between', cursor: 'pointer' }}
                            onClick={() => {
                              if (expanded) {
                                setExpandedMatchId(null);
                                return;
                              }
                              setExpandedMatchId(m.game_id);
                              if ((!m.participants || m.participants.length === 0) && !matchParticipants[m.game_id]) {
                                void api
                                  .metaMatchDetail(sumProfile.region, m.game_id, m.created_at, sumProfile.riot_id)
                                  .then((res) => {
                                    if (res.participants && res.participants.length > 0) {
                                      setMatchParticipants((prev) => ({ ...prev, [m.game_id]: res.participants! }));
                                    }
                                  })
                                  .catch(() => undefined);
                              }
                            }}
                          >
                            <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                              <img
                                src={assetUrl(f.champion_icon_url)}
                                alt={f.champion_name_zh}
                                style={{ width: 44, height: 44, borderRadius: 10, flexShrink: 0 }}
                              />
                              <div>
                                <div style={{ display: 'flex', alignItems: 'center', gap: 7, flexWrap: 'wrap' }}>
                                  <span className={`pill ${win ? 'win' : 'loss'}`}>{win ? '胜利' : '失败'}</span>
                                  <strong>{f.champion_name_zh}</strong>
                                  <span style={{ fontSize: 12, color: 'var(--text-muted)' }}>{m.game_type}</span>
                                  {f.is_mvp && <span className="pill accent">MVP</span>}
                                  {f.is_svp && <span className="pill">SVP</span>}
                                </div>
                                <div className="tabular" style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 3 }}>
                                  {num(f.kills)} / {num(f.deaths)} / {num(f.assists)} · OP评分 {num(f.op_score).toFixed(1)} · 伤害 {num(f.damage).toLocaleString()} · {Math.round(num(m.duration_sec) / 60)}分钟
                                </div>
                              </div>
                            </div>

                            <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                              {(f.items || []).slice(0, 6).map((it, idx) => (
                                <img
                                  key={`${it.id}-${idx}`}
                                  src={assetUrl(it.icon_url)}
                                  alt={it.name_zh}
                                  title={it.name_zh}
                                  style={{ width: 26, height: 26, borderRadius: 5 }}
                                />
                              ))}
                              {expanded ? <ChevronUp size={16} /> : <ChevronDown size={16} />}
                            </div>
                          </div>

                          {expanded && (
                            participants.length > 0 ? (
                              <div className="table-wrap" style={{ marginTop: 12 }}>
                                <table className="hx-table">
                                  <thead>
                                    <tr>
                                      <th>队伍</th>
                                      <th>玩家 / 英雄</th>
                                      <th>K/D/A</th>
                                      <th>伤害</th>
                                      <th>经济</th>
                                      <th>评分</th>
                                    </tr>
                                  </thead>
                                  <tbody>
                                    {participants.map((p, idx) => (
                                      <tr key={idx}>
                                        <td>
                                          <span className={`pill ${p.result === 'WIN' ? 'win' : 'loss'}`}>
                                            {p.team_key === 'BLUE' ? '蓝方' : '红方'}
                                          </span>
                                        </td>
                                        <td>
                                          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                                            <img
                                              src={assetUrl(p.champion_icon_url)}
                                              alt={p.champion_name_zh}
                                              style={{ width: 26, height: 26, borderRadius: 6 }}
                                            />
                                            <div>
                                              <div style={{ fontWeight: 600, fontSize: 12 }}>{p.riot_id}</div>
                                              <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>{p.champion_name_zh}</div>
                                            </div>
                                          </div>
                                        </td>
                                        <td className="tabular">{num(p.kills)}/{num(p.deaths)}/{num(p.assists)}</td>
                                        <td className="tabular">{num(p.damage).toLocaleString()}</td>
                                        <td className="tabular">{num(p.gold).toLocaleString()}</td>
                                        <td className="tabular" style={{ fontWeight: 700, color: 'var(--accent)' }}>
                                          {num(p.op_score).toFixed(1)}
                                        </td>
                                      </tr>
                                    ))}
                                  </tbody>
                                </table>
                              </div>
                            ) : (
                              <div className="hx-card-alt tabular" style={{ marginTop: 10, padding: 12, display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center', justifyContent: 'space-between' }}>
                                <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                                  {(f.spells || []).map((sp, si) => (
                                    <img key={si} src={assetUrl(sp.icon_url)} alt={sp.name_zh} title={sp.name_zh} style={{ width: 24, height: 24, borderRadius: 5 }} />
                                  ))}
                                  <span style={{ fontSize: 12, color: 'var(--text-secondary)', marginLeft: 4 }}>
                                    {f.position_zh || '综合'} · 对局均段 {m.average_tier || '-'}
                                  </span>
                                </div>
                                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, fontSize: 12 }}>
                                  <span className="pill">补刀 {num(f.cs)} ({num(f.cs_per_min).toFixed(1)}/分)</span>
                                  <span className="pill">DPM {num(f.dpm)}</span>
                                  <span className="pill">GPM {num(f.gpm)}</span>
                                  <span className="pill">承伤 {num(f.damage_taken).toLocaleString()}</span>
                                  <span className="pill">视野 {num(f.vision_score)}</span>
                                </div>
                              </div>
                            )
                          )}
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}
            </>
          )}
        </>
      ) : (
        <>
          <div className="filter-bar">
            <div className="segmented">
              <button
                type="button"
                className={`seg-btn ${tftTab === 'decks' ? 'active' : ''}`}
                onClick={() => setTftTab('decks')}
              >
                版本热门阵容
              </button>
              <button
                type="button"
                className={`seg-btn ${tftTab === 'champions' ? 'active' : ''}`}
                onClick={() => setTftTab('champions')}
              >
                弈子评级与神装
              </button>
              <button
                type="button"
                className={`seg-btn ${tftTab === 'augments' ? 'active' : ''}`}
                onClick={() => setTftTab('augments')}
              >
                海克斯强化推荐
              </button>
            </div>
            {tftData && <span className="pill accent">Set {tftData.set_number} · {tftData.patch}</span>}
          </div>

          {tftLoading || !tftData ? (
            <div className="skeleton-box" style={{ height: 260 }} />
          ) : tftTab === 'decks' ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
              {tftData.decks.map((dk) => (
                <div key={dk.id} className="hx-card" style={{ padding: 14 }}>
                  <div style={{ display: 'flex', flexWrap: 'wrap', justifyContent: 'space-between', gap: 10, marginBottom: 10 }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
                      <span className={tierBadgeClass(dk.tier)}>{dk.tier}</span>
                      <strong style={{ fontSize: 16 }}>{dk.name}</strong>
                      <span className="pill tabular">{dk.cost} 费成型</span>
                    </div>
                    <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }} className="tabular">
                      <span className="pill win">吃分 {(dk.top4_rate || 0).toFixed(1)}%</span>
                      <span className="pill accent">吃鸡 {(dk.win_rate || 0).toFixed(1)}%</span>
                      <span className="pill">均名 {(dk.avg_place || 0).toFixed(2)}</span>
                    </div>
                  </div>
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>
                    {dk.units.map((u, idx) => (
                      <div key={idx} style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', width: 52 }}>
                        <img
                          src={assetUrl(u.icon_url)}
                          alt={u.name}
                          style={{ width: 42, height: 42, borderRadius: 8, border: '1px solid var(--border-accent)' }}
                          loading="lazy"
                        />
                        <div style={{ fontSize: 11, textAlign: 'center', marginTop: 3, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis', width: '100%' }}>
                          {u.name}
                        </div>
                        <div style={{ display: 'flex', gap: 2, marginTop: 2 }}>
                          {(u.items || []).slice(0, 3).map((it, ii) => (
                            <img
                              key={ii}
                              src={assetUrl(it.icon_url)}
                              alt={it.name}
                              title={it.name}
                              style={{ width: 14, height: 14, borderRadius: 3 }}
                            />
                          ))}
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          ) : tftTab === 'champions' ? (
            <div className="cards-grid-3">
              {tftData.champions.slice(0, 60).map((c, idx) => (
                <div key={idx} className="hx-card" style={{ padding: 12, display: 'flex', alignItems: 'center', gap: 10 }}>
                  <img src={assetUrl(c.icon_url)} alt={c.name} style={{ width: 46, height: 46, borderRadius: 10 }} loading="lazy" />
                  <div style={{ flex: 1 }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                      <strong>{c.name}</strong>
                      <span className={tierBadgeClass(c.tier)}>{c.tier}</span>
                      <span className="pill">{c.cost}费</span>
                    </div>
                    <div className="tabular" style={{ fontSize: 11, color: 'var(--text-secondary)', marginTop: 3 }}>
                      吃分 {num(c.top4_rate).toFixed(1)}% · 吃鸡 {num(c.win_rate).toFixed(1)}% · 均名 {num(c.avg_place).toFixed(2)}
                    </div>
                    <div style={{ display: 'flex', gap: 4, marginTop: 6 }}>
                      {(c.bis_items || []).slice(0, 4).map((it, ii) => (
                        <img key={ii} src={assetUrl(it.icon_url)} alt={it.name} title={it.name} style={{ width: 22, height: 22, borderRadius: 4 }} />
                      ))}
                    </div>
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="cards-grid-3">
              {tftData.augments.slice(0, 90).map((a, idx) => (
                <div key={idx} className="hx-card" style={{ padding: 12, display: 'flex', gap: 10 }}>
                  <img src={assetUrl(a.icon_url)} alt={a.name} style={{ width: 38, height: 38, borderRadius: 8, background: '#040c16', flexShrink: 0 }} loading="lazy" />
                  <div>
                    <div style={{ fontWeight: 700 }}>{a.name}</div>
                    <div style={{ marginTop: 2 }}><span className="pill accent">{a.tier_label}</span></div>
                    <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 6 }}>{stripHtmlTags(a.description)}</div>
                  </div>
                </div>
              ))}
            </div>
          )}
        </>
      )}

      {(champLoading || activeChamp) && (
        <div className="modal-backdrop" onClick={() => setActiveChamp(null)}>
          <div className="modal-panel" onClick={(e) => e.stopPropagation()}>
            {champLoading || !activeChamp ? (
              <div className="skeleton-box" style={{ height: 280 }} />
            ) : (
              <>
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, marginBottom: 14 }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                    <img
                      src={assetUrl(activeChamp.encyclopedia.icon_url)}
                      alt={activeChamp.encyclopedia.name_zh}
                      style={{ width: 56, height: 56, borderRadius: 12, border: '1px solid var(--border-accent)' }}
                    />
                    <div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                        <h2 style={{ margin: 0, fontFamily: 'var(--font-display)', fontSize: 22 }}>
                          {activeChamp.encyclopedia.name_zh} · {activeChamp.encyclopedia.title_zh}
                        </h2>
                        <span className={tierBadgeClass(activeChamp.tier_label)}>{activeChamp.tier_label}</span>
                      </div>
                      <div className="tabular" style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 3 }}>
                        {activeChamp.region_zh} · {activeChamp.mode_zh} · {activeChamp.position_zh} · 胜率 {num(activeChamp.win_rate).toFixed(2)}% · 选取 {num(activeChamp.pick_rate).toFixed(2)}% · 禁用 {num(activeChamp.ban_rate).toFixed(2)}%
                      </div>
                    </div>
                  </div>
                  <button type="button" className="btn-ghost" onClick={() => setActiveChamp(null)} aria-label="关闭">
                    <X size={18} />
                  </button>
                </div>

                <div className="segmented" style={{ marginBottom: 14 }}>
                  {[
                    { k: 'build', label: '出装与符文' },
                    { k: 'skills', label: '技能与属性成长' },
                    { k: 'matchups', label: '对线克制与搭档' },
                    { k: 'compare', label: '跨服对比与海克斯' },
                  ].map((t) => (
                    <button
                      key={t.k}
                      type="button"
                      className={`seg-btn ${champModalTab === t.k ? 'active' : ''}`}
                      onClick={() => setChampModalTab(t.k as typeof champModalTab)}
                    >
                      {t.label}
                    </button>
                  ))}
                </div>

                {champModalTab === 'build' && (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
                    <div className="cards-grid-2">
                      <div className="hx-card-alt" style={{ padding: 12 }}>
                        <div style={{ fontWeight: 700, marginBottom: 8 }}>核心三件套推荐</div>
                        {activeChamp.core_items.slice(0, 4).map((opt, idx) => (
                          <div key={idx} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', padding: '6px 0', borderBottom: '1px solid var(--border-subtle)' }}>
                            <div style={{ display: 'flex', gap: 6 }}>
                              {opt.items.map((it, ii) => (
                                <img key={ii} src={assetUrl(it.icon_url)} alt={it.name_zh} title={it.name_zh} style={{ width: 32, height: 32, borderRadius: 6 }} />
                              ))}
                            </div>
                            <div className="tabular" style={{ fontSize: 12 }}>
                              <strong style={{ color: 'var(--win)' }}>{num(opt.win_rate).toFixed(1)}%</strong> · 选取 {num(opt.pick_rate).toFixed(1)}%
                            </div>
                          </div>
                        ))}
                      </div>

                      <div className="hx-card-alt" style={{ padding: 12 }}>
                        <div style={{ fontWeight: 700, marginBottom: 8 }}>鞋子与出门装</div>
                        {activeChamp.boots.slice(0, 3).map((opt, idx) => (
                          <div key={idx} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', padding: '6px 0' }}>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                              {opt.items.map((it, ii) => (
                                <React.Fragment key={ii}>
                                  <img src={assetUrl(it.icon_url)} alt={it.name_zh} style={{ width: 30, height: 30, borderRadius: 6 }} />
                                  <span style={{ fontSize: 12 }}>{it.name_zh}</span>
                                </React.Fragment>
                              ))}
                            </div>
                            <div className="tabular" style={{ fontSize: 12 }}>
                              <strong style={{ color: 'var(--accent)' }}>{num(opt.win_rate).toFixed(1)}%</strong>
                            </div>
                          </div>
                        ))}
                      </div>
                    </div>

                    {activeChamp.runes.length > 0 && (
                      <div className="hx-card-alt" style={{ padding: 12 }}>
                        <div style={{ fontWeight: 700, marginBottom: 10 }}>主推符文配置</div>
                        <div className="cards-grid-2">
                          {activeChamp.runes.slice(0, 2).map((rp, idx) => (
                            <div key={idx} className="hx-card" style={{ padding: 10 }}>
                              <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 8 }} className="tabular">
                                <span className="pill accent">{rp.primary_style.name_zh} + {rp.secondary_style.name_zh}</span>
                                <span style={{ fontSize: 12 }}>胜率 <strong style={{ color: 'var(--win)' }}>{num(rp.win_rate).toFixed(1)}%</strong></span>
                              </div>
                              <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
                                {rp.primary_runes.map((r) => (
                                  <img key={r.id} src={assetUrl(r.icon_url)} title={r.name_zh} alt={r.name_zh} style={{ width: 28, height: 28, borderRadius: 99, background: '#040c16' }} />
                                ))}
                                <span style={{ color: 'var(--text-muted)' }}>|</span>
                                {rp.secondary_runes.map((r) => (
                                  <img key={r.id} src={assetUrl(r.icon_url)} title={r.name_zh} alt={r.name_zh} style={{ width: 24, height: 24, borderRadius: 99, background: '#040c16' }} />
                                ))}
                              </div>
                            </div>
                          ))}
                        </div>
                      </div>
                    )}
                  </div>
                )}

                {champModalTab === 'skills' && (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
                    <div className="hx-card-alt" style={{ padding: 12, fontSize: 13, color: 'var(--text-secondary)', lineHeight: 1.6 }}>
                      {activeChamp.encyclopedia.lore}
                    </div>

                    <div className="hx-card-alt" style={{ padding: 12 }}>
                      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: 10, gap: 12, flexWrap: 'wrap' }}>
                        <strong>基础属性演算器 (Lv.{statLevel})</strong>
                        <input
                          type="range"
                          min={1}
                          max={18}
                          value={statLevel}
                          onChange={(e) => setStatLevel(Number(e.target.value))}
                        />
                      </div>
                      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(130px, 1fr))', gap: 8 }} className="tabular">
                        <div className="pill">生命: {formatStat(activeChamp.encyclopedia.stats.hp, activeChamp.encyclopedia.stats.hp_per_level, statLevel)}</div>
                        <div className="pill">攻击: {formatStat(activeChamp.encyclopedia.stats.attack_damage, activeChamp.encyclopedia.stats.attack_damage_per_level, statLevel)}</div>
                        <div className="pill">护甲: {formatStat(activeChamp.encyclopedia.stats.armor, activeChamp.encyclopedia.stats.armor_per_level, statLevel)}</div>
                        <div className="pill">魔抗: {formatStat(activeChamp.encyclopedia.stats.magic_resist, activeChamp.encyclopedia.stats.magic_resist_per_level, statLevel)}</div>
                        <div className="pill">移速: {activeChamp.encyclopedia.stats.move_speed}</div>
                        <div className="pill">射程: {activeChamp.encyclopedia.stats.attack_range}</div>
                      </div>
                    </div>

                    {[activeChamp.encyclopedia.passive, ...activeChamp.encyclopedia.spells].map((sp, i) => (
                      <div key={i} className="hx-card-alt" style={{ padding: 12, display: 'flex', gap: 12 }}>
                        <img src={assetUrl(sp.icon_url)} alt={sp.name} style={{ width: 44, height: 44, borderRadius: 8, flexShrink: 0 }} />
                        <div>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                            <span className="pill accent">{sp.slot || '被动'}</span>
                            <strong>{sp.name}</strong>
                            {sp.cooldown && <span className="pill tabular">冷却 {sp.cooldown}s</span>}
                          </div>
                          <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 5, lineHeight: 1.55 }}>
                            {stripHtmlTags(sp.description)}
                          </div>
                        </div>
                      </div>
                    ))}
                  </div>
                )}

                {champModalTab === 'matchups' && (
                  <div className="cards-grid-2">
                    <div className="hx-card-alt" style={{ padding: 12 }}>
                      <div style={{ fontWeight: 700, marginBottom: 8, color: 'var(--win)' }}>优势对位 (易克制)</div>
                      {activeChamp.counters_easy.slice(0, 6).map((c) => (
                        <div
                          key={c.opponent_key}
                          onClick={() => openChampion(c.opponent_key)}
                          style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', padding: '7px 4px', cursor: 'pointer', borderBottom: '1px solid var(--border-subtle)' }}
                        >
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                            <img src={assetUrl(c.opponent_icon_url)} alt={c.opponent_name_zh} style={{ width: 28, height: 28, borderRadius: 6 }} />
                            <span>{c.opponent_name_zh}</span>
                          </div>
                          <span className="tabular" style={{ color: 'var(--win)', fontWeight: 700 }}>{num(c.win_rate).toFixed(1)}%</span>
                        </div>
                      ))}
                    </div>

                    <div className="hx-card-alt" style={{ padding: 12 }}>
                      <div style={{ fontWeight: 700, marginBottom: 8, color: 'var(--danger)' }}>劣势对位 (难处理)</div>
                      {activeChamp.counters_hard.slice(0, 6).map((c) => (
                        <div
                          key={c.opponent_key}
                          onClick={() => openChampion(c.opponent_key)}
                          style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', padding: '7px 4px', cursor: 'pointer', borderBottom: '1px solid var(--border-subtle)' }}
                        >
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                            <img src={assetUrl(c.opponent_icon_url)} alt={c.opponent_name_zh} style={{ width: 28, height: 28, borderRadius: 6 }} />
                            <span>{c.opponent_name_zh}</span>
                          </div>
                          <span className="tabular" style={{ color: 'var(--danger)', fontWeight: 700 }}>{num(c.win_rate).toFixed(1)}%</span>
                        </div>
                      ))}
                    </div>
                  </div>
                )}

                {champModalTab === 'compare' && (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
                    <div className="table-wrap">
                      <table className="hx-table">
                        <thead>
                          <tr>
                            <th>大区</th>
                            <th>位置</th>
                            <th>层级</th>
                            <th>胜率</th>
                            <th>选取</th>
                            <th>禁用</th>
                          </tr>
                        </thead>
                        <tbody>
                          {activeChamp.region_comparisons.map((rc, idx) => (
                            <tr key={idx}>
                              <td>{rc.region_zh}</td>
                              <td>{rc.position}</td>
                              <td><span className={tierBadgeClass(rc.tier_label)}>{rc.tier_label}</span></td>
                              <td className="tabular" style={{ fontWeight: 700 }}>{num(rc.win_rate).toFixed(2)}%</td>
                              <td className="tabular">{num(rc.pick_rate).toFixed(2)}%</td>
                              <td className="tabular">{num(rc.ban_rate).toFixed(2)}%</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>

                    {activeChamp.augments.length > 0 && (
                      <div className="cards-grid-2">
                        {activeChamp.augments.slice(0, 8).map((a) => (
                          <div key={a.id} className="hx-card-alt" style={{ padding: 10, display: 'flex', gap: 10, alignItems: 'center' }}>
                            <img src={assetUrl(a.icon_url)} alt={a.name} style={{ width: 32, height: 32, borderRadius: 6, background: '#040c16' }} />
                            <div style={{ flex: 1 }}>
                              <div style={{ fontWeight: 700, fontSize: 13 }}>{a.name}</div>
                              <div className="tabular" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
                                {a.rarity_label} · 胜率 {num(a.win_rate).toFixed(1)}% · 选取 {num(a.pick_rate).toFixed(1)}%
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                )}
              </>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
