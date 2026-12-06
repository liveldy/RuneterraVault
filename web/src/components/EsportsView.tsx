import React, { useEffect, useMemo, useState } from 'react';
import { Award, ExternalLink, Search, Trophy, Users, X } from 'lucide-react';
import { api, assetUrl, isAndroidApp } from '../api';
import type {
  EsportsClubDetailResponse,
  EsportsClubSummary,
  EsportsOverviewResponse,
  EsportsPlayerDetailResponse,
  EsportsPlayerSummary,
  EsportsTftOverviewResponse,
  EsportsTournamentDetailResponse,
} from '../types';

interface EsportsViewProps {
  onOpenChampion: (key: string) => void;
  onLookupSummoner: (region: string, riotId: string) => void;
}

function num(v?: number | null): number {
  return typeof v === 'number' && Number.isFinite(v) ? v : 0;
}

function openExternal(url: string): void {
  if (!url) return;
  if (isAndroidApp() && window.RuneterraVaultAndroid?.openExternalUrl) {
    window.RuneterraVaultAndroid.openExternalUrl(url);
    return;
  }
  window.open(url, '_blank', 'noopener,noreferrer');
}

function guessOverseasSummoner(soloIds?: string[]): { region: string; riotId: string } | null {
  if (!soloIds || soloIds.length === 0) return null;
  for (const raw of soloIds) {
    const clean = raw.trim();
    if (!clean) continue;
    if (clean.includes('#')) {
      const tag = clean.split('#')[1].toUpperCase();
      if (tag.startsWith('KR')) return { region: 'kr', riotId: clean };
      if (tag.startsWith('EUW')) return { region: 'euw', riotId: clean };
      if (tag.startsWith('NA')) return { region: 'na', riotId: clean };
      if (tag.startsWith('TW')) return { region: 'tw', riotId: clean };
      return { region: 'kr', riotId: clean };
    }
  }
  return { region: 'kr', riotId: `${soloIds[0]}#KR1` };
}

export const EsportsView: React.FC<EsportsViewProps> = ({
  onOpenChampion,
  onLookupSummoner,
}) => {
  const [game, setGame] = useState<'lol' | 'tft'>('lol');
  const [tab, setTab] = useState<'tournaments' | 'players' | 'teams'>('tournaments');
  const [overview, setOverview] = useState<EsportsOverviewResponse | null>(null);
  const [tftOverview, setTftOverview] = useState<EsportsTftOverviewResponse | null>(null);

  // Players directory
  const [players, setPlayers] = useState<EsportsPlayerSummary[]>([]);
  const [playerQuery, setPlayerQuery] = useState('');
  const [playerRegion, setPlayerRegion] = useState('');
  const [playerRole, setPlayerRole] = useState('');

  // Teams directory
  const [clubs, setClubs] = useState<EsportsClubSummary[]>([]);
  const [clubRegion, setClubRegion] = useState('');

  // Modals
  const [tourneyDetail, setTourneyDetail] = useState<EsportsTournamentDetailResponse | null>(null);
  const [playerDetail, setPlayerDetail] = useState<EsportsPlayerDetailResponse | null>(null);
  const [clubDetail, setClubDetail] = useState<EsportsClubDetailResponse | null>(null);
  const [modalLoading, setModalLoading] = useState(false);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setTourneyDetail(null);
        setPlayerDetail(null);
        setClubDetail(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  useEffect(() => {
    let alive = true;
    api
      .esportsOverview()
      .then((res) => {
        if (!alive) return;
        setOverview(res);
        setPlayers(res.hot_players || []);
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  useEffect(() => {
    if (game === 'tft' && !tftOverview) {
      api
        .esportsTftOverview()
        .then((res) => setTftOverview(res))
        .catch(() => undefined);
    }
  }, [game, tftOverview]);

  useEffect(() => {
    if (tab !== 'players') return;
    let alive = true;
    const t = setTimeout(() => {
      api
        .esportsPlayers(playerQuery, playerRegion, playerRole, 60, 0)
        .then((res) => {
          if (alive) setPlayers(res.items || []);
        })
        .catch(() => undefined);
    }, 220);
    return () => {
      alive = false;
      clearTimeout(t);
    };
  }, [tab, playerQuery, playerRegion, playerRole]);

  useEffect(() => {
    if (tab === 'teams' && clubs.length === 0) {
      api
        .esportsTeams()
        .then((res) => setClubs(res.items || []))
        .catch(() => undefined);
    }
  }, [tab, clubs.length]);

  const openTournament = async (page: string) => {
    setModalLoading(true);
    try {
      const res = await api.esportsTournament(page);
      setTourneyDetail(res);
    } finally {
      setModalLoading(false);
    }
  };

  const openPlayer = async (id: string) => {
    setModalLoading(true);
    try {
      const res = await api.esportsPlayerDetail(id);
      setPlayerDetail(res);
    } finally {
      setModalLoading(false);
    }
  };

  const openClub = async (id: string) => {
    setModalLoading(true);
    try {
      const res = await api.esportsTeamDetail(id);
      setClubDetail(res);
    } finally {
      setModalLoading(false);
    }
  };

  const filteredClubs = useMemo(() => {
    if (!clubRegion) return clubs;
    return clubs.filter((c) => c.region_zh === clubRegion || c.region === clubRegion);
  }, [clubs, clubRegion]);

  return (
    <div>
      <div className="page-header">
        <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <h1 className="page-title">全球赛事档案馆</h1>
          {overview && <span className="pill accent tabular">{overview.total_players} 位荣誉选手</span>}
        </div>
        <div className="segmented">
          <button
            type="button"
            className={`seg-btn ${game === 'lol' ? 'active' : ''}`}
            onClick={() => setGame('lol')}
          >
            英雄联盟 S赛 / MSI
          </button>
          <button
            type="button"
            className={`seg-btn ${game === 'tft' ? 'active' : ''}`}
            onClick={() => setGame('tft')}
          >
            云顶之弈国际赛
          </button>
        </div>
      </div>

      {game === 'lol' ? (
        <>
          <div className="filter-bar">
            <div className="segmented">
              <button
                type="button"
                className={`seg-btn ${tab === 'tournaments' ? 'active' : ''}`}
                onClick={() => setTab('tournaments')}
              >
                全球总决赛 & MSI
              </button>
              <button
                type="button"
                className={`seg-btn ${tab === 'players' ? 'active' : ''}`}
                onClick={() => setTab('players')}
              >
                荣誉选手库
              </button>
              <button
                type="button"
                className={`seg-btn ${tab === 'teams' ? 'active' : ''}`}
                onClick={() => setTab('teams')}
              >
                战队俱乐部
              </button>
            </div>
          </div>

          {tab === 'tournaments' && (
            !overview ? (
              <div className="skeleton-box" style={{ height: 300 }} />
            ) : (
              <div style={{ display: 'flex', flexDirection: 'column', gap: 22 }}>
                <div>
                  <h2 style={{ fontFamily: 'var(--font-display)', fontSize: 18, margin: '0 0 12px' }}>
                    英雄联盟全球总决赛 Worlds
                  </h2>
                  <div className="cards-grid-3">
                    {overview.worlds.map((t) => (
                      <div
                        key={t.overview_page}
                        className="hx-card"
                        style={{ padding: 14, cursor: 'pointer' }}
                        onClick={() => void openTournament(t.overview_page)}
                      >
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                          <span className="pill accent tabular">{t.code}</span>
                          <span style={{ fontSize: 12, color: 'var(--text-muted)' }}>{t.country_zh || t.year}</span>
                        </div>
                        <div style={{ fontWeight: 700, fontSize: 15, marginBottom: 8 }}>{t.name_zh}</div>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                          {t.champion_logo_url && (
                            <img src={assetUrl(t.champion_logo_url)} alt={t.champion_zh} style={{ width: 22, height: 22, objectFit: 'contain', flexShrink: 0 }} />
                          )}
                          <span>冠军: <strong style={{ color: 'var(--accent)' }}>{t.champion_zh || t.champion || '待定'}</strong></span>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>

                <div>
                  <h2 style={{ fontFamily: 'var(--font-display)', fontSize: 18, margin: '0 0 12px' }}>
                    季中冠军赛 MSI
                  </h2>
                  <div className="cards-grid-3">
                    {overview.msi.map((t) => (
                      <div
                        key={t.overview_page}
                        className="hx-card"
                        style={{ padding: 14, cursor: 'pointer' }}
                        onClick={() => void openTournament(t.overview_page)}
                      >
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                          <span className="pill accent tabular">{t.code}</span>
                          <span style={{ fontSize: 12, color: 'var(--text-muted)' }}>{t.country_zh || t.year}</span>
                        </div>
                        <div style={{ fontWeight: 700, fontSize: 15, marginBottom: 8 }}>{t.name_zh}</div>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                          {t.champion_logo_url && (
                            <img src={assetUrl(t.champion_logo_url)} alt={t.champion_zh} style={{ width: 22, height: 22, objectFit: 'contain', flexShrink: 0 }} />
                          )}
                          <span>冠军: <strong style={{ color: 'var(--accent)' }}>{t.champion_zh || t.champion || '待定'}</strong></span>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
            )
          )}

          {tab === 'players' && (
            <>
              <div className="hx-card" style={{ padding: '14px 16px', marginBottom: 14 }}>
                <div className="filter-bar" style={{ marginBottom: 0 }}>
                  <div style={{ position: 'relative', flex: '1 1 200px' }}>
                    <Search size={15} style={{ position: 'absolute', left: 10, top: 10, color: 'var(--text-muted)' }} />
                    <input
                      className="hx-input"
                      style={{ width: '100%', paddingLeft: 32 }}
                      placeholder="搜索选手 ID / 战队..."
                      value={playerQuery}
                      onChange={(e) => setPlayerQuery(e.target.value)}
                    />
                  </div>
                  <select className="hx-select" value={playerRegion} onChange={(e) => setPlayerRegion(e.target.value)} aria-label="赛区">
                    <option value="">全部赛区</option>
                    {(overview?.region_facets || []).map((r) => (
                      <option key={r} value={r}>{r}</option>
                    ))}
                  </select>
                  <select className="hx-select" value={playerRole} onChange={(e) => setPlayerRole(e.target.value)} aria-label="位置">
                    <option value="">全部位置</option>
                    {(overview?.role_facets || []).map((r) => (
                      <option key={r} value={r}>{r}</option>
                    ))}
                  </select>
                </div>
              </div>

              <div className="cards-grid-3">
                {players.map((p) => (
                  <div
                    key={p.id}
                    className="hx-card"
                    style={{ padding: 14, display: 'flex', gap: 12, cursor: 'pointer', alignItems: 'center' }}
                    onClick={() => void openPlayer(p.id)}
                  >
                    <img
                      src={assetUrl(p.portrait_url) || './icon-256.png'}
                      alt={p.display_name}
                      style={{ width: 54, height: 54, borderRadius: 12, objectFit: 'cover', background: '#040c16', flexShrink: 0 }}
                      loading="lazy"
                    />
                    <div style={{ flex: 1 }}>
                      <div style={{ fontWeight: 700, fontSize: 15 }}>{p.display_name}</div>
                      <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 2 }}>
                        {p.team_zh} · {p.role_zh} · {p.region_zh}
                      </div>
                      <div style={{ display: 'flex', gap: 6, marginTop: 6, flexWrap: 'wrap' }}>
                        {p.best_honor_label && <span className="pill accent">{p.best_honor_label}</span>}
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            </>
          )}

          {tab === 'teams' && (
            <>
              <div className="filter-bar">
                <select className="hx-select" value={clubRegion} onChange={(e) => setClubRegion(e.target.value)}>
                  <option value="">全部赛区战队</option>
                  {Array.from(new Set(clubs.map((c) => c.region_zh).filter(Boolean))).map((r) => (
                    <option key={r} value={r}>{r}</option>
                  ))}
                </select>
              </div>
              <div className="cards-grid-3">
                {filteredClubs.map((c) => (
                  <div
                    key={c.id}
                    className="hx-card"
                    style={{ padding: 14, cursor: 'pointer', display: 'flex', gap: 12, alignItems: 'center' }}
                    onClick={() => void openClub(c.id)}
                  >
                    <img
                      src={assetUrl(c.logo_url) || './icon-256.png'}
                      alt={c.display_name}
                      style={{ width: 48, height: 48, objectFit: 'contain', borderRadius: 8, background: '#040c16', padding: 4, flexShrink: 0 }}
                      loading="lazy"
                    />
                    <div style={{ flex: 1 }}>
                      <div style={{ fontWeight: 700 }}>{c.display_name}</div>
                      <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 2 }}>
                        {c.region_zh} · 参赛 {c.appearances} 次
                      </div>
                      <div style={{ display: 'flex', gap: 6, marginTop: 6, flexWrap: 'wrap' }}>
                        {c.best_honor_label && <span className="pill accent">{c.best_honor_label}</span>}
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            </>
          )}
        </>
      ) : !tftOverview ? (
        <div className="skeleton-box" style={{ height: 280 }} />
      ) : (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 20 }}>
          <div className="cards-grid-3">
            {tftOverview.tournaments.map((t) => (
              <div key={t.page} className="hx-card" style={{ padding: 14 }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 6 }}>
                  <span className="pill accent tabular">{t.short_name || t.year}</span>
                  <span style={{ fontSize: 12, color: 'var(--text-muted)' }}>{t.country_zh}</span>
                </div>
                <div style={{ fontWeight: 700, marginBottom: 6 }}>{t.name}</div>
                <div style={{ fontSize: 13 }}>
                  冠军: <strong style={{ color: 'var(--accent)' }}>{t.champion || '待定'}</strong>
                </div>
                {t.prizepool_usd && <div className="tabular" style={{ fontSize: 12, color: 'var(--text-muted)', marginTop: 4 }}>奖金 {t.prizepool_usd}</div>}
              </div>
            ))}
          </div>

          <div className="table-wrap">
            <table className="hx-table">
              <thead>
                <tr>
                  <th>#</th>
                  <th>国际赛选手</th>
                  <th>赛区</th>
                  <th>冠军数</th>
                  <th>前四数</th>
                  <th>参赛次</th>
                  <th>最近赛事</th>
                </tr>
              </thead>
              <tbody>
                {tftOverview.top_players.slice(0, 40).map((p) => (
                  <tr key={p.player}>
                    <td className="tabular">{p.rank}</td>
                    <td style={{ fontWeight: 700 }}>{p.player}</td>
                    <td>{p.country_zh}</td>
                    <td className="tabular" style={{ color: 'var(--accent)', fontWeight: 700 }}>{p.titles}</td>
                    <td className="tabular">{p.top4_count}</td>
                    <td className="tabular">{p.appearances}</td>
                    <td style={{ color: 'var(--text-secondary)', fontSize: 12 }}>{p.latest_event}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Tournament Modal */}
      {(tourneyDetail || modalLoading) && tourneyDetail && (
        <div className="modal-backdrop" onClick={() => setTourneyDetail(null)}>
          <div className="modal-panel" onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 14 }}>
              <div>
                <span className="pill accent">{tourneyDetail.summary.code}</span>
                <h2 style={{ margin: '6px 0 0', fontFamily: 'var(--font-display)', fontSize: 21 }}>
                  {tourneyDetail.summary.name_zh}
                </h2>
              </div>
              <button type="button" className="btn-ghost" onClick={() => setTourneyDetail(null)}><X size={18} /></button>
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
              <div className="hx-card-alt" style={{ padding: 12 }}>
                <div style={{ fontWeight: 700, marginBottom: 8 }}>最终排名与参赛阵容</div>
                {tourneyDetail.standings.slice(0, 12).map((st, idx) => (
                  <div key={idx} style={{ padding: '8px 0', borderBottom: '1px solid var(--border-subtle)', display: 'flex', flexWrap: 'wrap', justifyContent: 'space-between', gap: 10, alignItems: 'center' }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                      <span className="pill tabular">{st.place_label || `#${st.place_number}`}</span>
                      {st.team_logo_url && <img src={assetUrl(st.team_logo_url)} alt={st.team_zh} style={{ width: 24, height: 24, objectFit: 'contain' }} />}
                      <strong>{st.team_zh}</strong>
                    </div>
                    <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                      {(st.roster || []).slice(0, 6).map((rm) => (
                        <button
                          key={rm.player_id || rm.display_name}
                          type="button"
                          className="btn-ghost"
                          style={{ padding: '4px 8px', fontSize: 12 }}
                          onClick={() => {
                            setTourneyDetail(null);
                            void openPlayer(rm.player_id || rm.display_name);
                          }}
                        >
                          {rm.display_name}
                        </button>
                      ))}
                    </div>
                  </div>
                ))}
              </div>

              <div className="hx-card-alt" style={{ padding: 12 }}>
                <div style={{ fontWeight: 700, marginBottom: 8 }}>高热度英雄 (点击联动至数据详情)</div>
                <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }}>
                  {tourneyDetail.champion_stats.slice(0, 16).map((cs) => (
                    <button
                      key={cs.champion.key}
                      type="button"
                      className="btn-ghost"
                      style={{ padding: '6px 10px' }}
                      onClick={() => {
                        setTourneyDetail(null);
                        onOpenChampion(cs.champion.key);
                      }}
                    >
                      <img src={assetUrl(cs.champion.icon_url)} alt={cs.champion.name_zh} style={{ width: 24, height: 24, borderRadius: 5 }} />
                      <span>{cs.champion.name_zh}</span>
                      <span className="tabular" style={{ color: 'var(--accent)' }}>{num(cs.win_rate).toFixed(0)}%</span>
                    </button>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Player Modal */}
      {playerDetail && (
        <div className="modal-backdrop" onClick={() => setPlayerDetail(null)}>
          <div className="modal-panel" onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12, marginBottom: 14 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                <img
                  src={assetUrl(playerDetail.summary.portrait_url) || './icon-256.png'}
                  alt={playerDetail.summary.display_name}
                  style={{ width: 64, height: 64, borderRadius: 14, objectFit: 'cover', border: '1px solid var(--border-accent)' }}
                />
                <div>
                  <h2 style={{ margin: 0, fontFamily: 'var(--font-display)', fontSize: 22 }}>
                    {playerDetail.summary.display_name}
                  </h2>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)', marginTop: 3 }}>
                    {playerDetail.summary.team_zh} · {playerDetail.summary.role_zh} · {playerDetail.summary.region_zh}
                  </div>
                  {(() => {
                    const guess = guessOverseasSummoner(playerDetail.soloqueue_ids);
                    if (!guess) return null;
                    return (
                      <button
                        type="button"
                        className="btn-primary"
                        style={{ marginTop: 8, padding: '5px 12px', fontSize: 12 }}
                        onClick={() => {
                          setPlayerDetail(null);
                          onLookupSummoner(guess.region, guess.riotId);
                        }}
                      >
                        <ExternalLink size={13} />
                        查询外服实时战绩 ({guess.riotId})
                      </button>
                    );
                  })()}
                </div>
              </div>
              <button type="button" className="btn-ghost" onClick={() => setPlayerDetail(null)}><X size={18} /></button>
            </div>

            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(120px, 1fr))', gap: 10, marginBottom: 14 }} className="tabular">
              <div className="hx-card-alt" style={{ padding: 10 }}><div style={{ fontSize: 11, color: 'var(--text-muted)' }}>国际赛场次</div><strong style={{ fontSize: 17 }}>{playerDetail.career_stats.games}</strong></div>
              <div className="hx-card-alt" style={{ padding: 10 }}><div style={{ fontSize: 11, color: 'var(--text-muted)' }}>总胜率</div><strong style={{ fontSize: 17, color: 'var(--win)' }}>{num(playerDetail.career_stats.win_rate).toFixed(1)}%</strong></div>
              <div className="hx-card-alt" style={{ padding: 10 }}><div style={{ fontSize: 11, color: 'var(--text-muted)' }}>KDA</div><strong style={{ fontSize: 17, color: 'var(--accent)' }}>{num(playerDetail.career_stats.kda).toFixed(2)}</strong></div>
              <div className="hx-card-alt" style={{ padding: 10 }}><div style={{ fontSize: 11, color: 'var(--text-muted)' }}>英雄池</div><strong style={{ fontSize: 17 }}>{playerDetail.career_stats.unique_champions}</strong></div>
            </div>

            <div className="hx-card-alt" style={{ padding: 12, marginBottom: 14 }}>
              <div style={{ fontWeight: 700, marginBottom: 8 }}>招牌英雄 (点击跳转数据百科)</div>
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                {playerDetail.champion_pool.slice(0, 10).map((cp) => (
                  <button
                    key={cp.champion.key}
                    type="button"
                    className="btn-ghost"
                    style={{ padding: '6px 10px' }}
                    onClick={() => {
                      setPlayerDetail(null);
                      onOpenChampion(cp.champion.key);
                    }}
                  >
                    <img src={assetUrl(cp.champion.icon_url)} alt={cp.champion.name_zh} style={{ width: 24, height: 24, borderRadius: 6 }} />
                    <span>{cp.champion.name_zh}</span>
                    <span className="tabular" style={{ fontSize: 11, color: 'var(--accent)' }}>{cp.games}场 {num(cp.win_rate).toFixed(0)}%</span>
                  </button>
                ))}
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Club Modal */}
      {clubDetail && (
        <div className="modal-backdrop" onClick={() => setClubDetail(null)}>
          <div className="modal-panel" onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 14 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                <img src={assetUrl(clubDetail.summary.logo_url) || './icon-256.png'} alt={clubDetail.summary.display_name} style={{ width: 50, height: 50, objectFit: 'contain' }} />
                <div>
                  <h2 style={{ margin: 0, fontFamily: 'var(--font-display)', fontSize: 21 }}>{clubDetail.summary.display_name}</h2>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{clubDetail.summary.region_zh} · {clubDetail.summary.best_honor_label}</div>
                </div>
              </div>
              <button type="button" className="btn-ghost" onClick={() => setClubDetail(null)}><X size={18} /></button>
            </div>
            <div className="hx-card-alt" style={{ padding: 12 }}>
              <div style={{ fontWeight: 700, marginBottom: 8 }}>历届世界赛成绩</div>
              {clubDetail.history.map((h, i) => (
                <div key={i} style={{ display: 'flex', justifyContent: 'space-between', padding: '7px 0', borderBottom: '1px solid var(--border-subtle)', fontSize: 13 }}>
                  <span>{h.name}</span>
                  <span className="pill accent">{h.place_label}</span>
                </div>
              ))}
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
