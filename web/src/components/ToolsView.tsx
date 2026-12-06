import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  ArrowLeft,
  Edit3,
  Play,
  Plus,
  Search,
  Square,
  Trash2,
  Volume2,
  VolumeX,
  X,
} from 'lucide-react';
import { api, assetUrl } from '../api';
import {
  S19WebAudioEngine,
  buildNotePattern,
  resolveStemForTrack,
  type RollNoteBlock,
} from '../audio/S19WebAudioEngine';
import type { HolosSession } from '../holosAuth';
import type {
  ChampionQuoteRecord,
  MixerCatalogResponse,
  MixerUnitTrack,
  QuoteChampionItem,
  ToolDescriptor,
} from '../types';

interface ToolsViewProps {
  session: HolosSession | null;
}

interface TrackControlState {
  active: boolean;
  muted: boolean;
  volume: number;
}

const FALLBACK_WEB_TOOLS: ToolDescriptor[] = [
  {
    id: 's19-mixer',
    name: '棱彩音乐盛典调音器',
    englishName: 'S19 Prismatic Tour Mixer',
    iconKey: 'tool_mixer',
    iconUrl: '/tool-icons/tool_mixer.png',
    desktopOnly: false,
  },
  {
    id: 'quotes',
    name: '联盟语录集锦',
    englishName: 'Runeterra Champion Voice Quotes',
    iconKey: 'tool_quotes',
    iconUrl: '/tool-icons/tool_quotes.png',
    desktopOnly: false,
  },
];

export const ToolsView: React.FC<ToolsViewProps> = ({ session }) => {
  const [tools, setTools] = useState<ToolDescriptor[]>(FALLBACK_WEB_TOOLS);
  const [activeToolId, setActiveToolId] = useState<string | null>(null);

  useEffect(() => {
    let alive = true;
    api
      .toolsList()
      .then((res) => {
        if (!alive) return;
        const allowed = (res.tools || []).filter((t) => !t.desktopOnly);
        if (allowed.length > 0) setTools(allowed);
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  if (!activeToolId) {
    return (
      <div>
        <div className="page-header">
          <h1 className="page-title">工具</h1>
        </div>
        <div className="tools-hub-grid">
          {tools.map((tool) => (
            <button
              key={tool.id}
              type="button"
              className="tool-icon-card"
              onClick={() => setActiveToolId(tool.id)}
            >
              <img src={assetUrl(tool.iconUrl)} alt={tool.name} />
              <div className="tool-icon-card-title">{tool.name}</div>
            </button>
          ))}
        </div>
      </div>
    );
  }

  return (
    <div>
      <div style={{ marginBottom: 14 }}>
        <button type="button" className="btn-ghost" onClick={() => setActiveToolId(null)}>
          <ArrowLeft size={16} />
          返回工具列表
        </button>
      </div>
      {activeToolId === 's19-mixer' ? (
        <S19MixerPanel />
      ) : (
        <QuotesPanel session={session} />
      )}
    </div>
  );
};

const S19MixerPanel: React.FC = () => {
  const [catalog, setCatalog] = useState<MixerCatalogResponse | null>(null);
  const [act, setAct] = useState<'Act1' | 'Act2'>('Act1');
  const [phase, setPhase] = useState<'Prep' | 'Battle'>('Battle');
  const [tier, setTier] = useState<'Bronze' | 'Silver' | 'Gold'>('Gold');
  const [trackState, setTrackState] = useState<Record<string, TrackControlState>>({});
  const [isPlaying, setIsPlaying] = useState(false);
  const [isLoadingAudio, setIsLoadingAudio] = useState(false);
  const [audioError, setAudioError] = useState('');

  const engineRef = useRef<S19WebAudioEngine | null>(null);
  const canvasRef = useRef<HTMLCanvasElement | null>(null);

  useEffect(() => {
    engineRef.current = new S19WebAudioEngine();
    return () => {
      engineRef.current?.dispose();
    };
  }, []);

  useEffect(() => {
    let alive = true;
    api
      .mixerCatalog()
      .then((res) => {
        if (!alive) return;
        setCatalog(res);
        const initial: Record<string, TrackControlState> = {};
        for (const t of res.tracks || []) {
          initial[t.id] = { active: t.defaultActive, muted: false, volume: 0.9 };
        }
        setTrackState(initial);
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  const actInfo = catalog?.actMeta?.[act];
  const bpm = actInfo?.bpm || (act === 'Act2' ? 124 : 94);
  const loopSeconds = actInfo?.loopSeconds || (act === 'Act2' ? 61.9 : 81.7);
  const loopBars = actInfo?.loopBars || 32;

  const activeBandSet = useMemo(() => {
    const s = new Set<string>();
    for (const t of catalog?.tracks || []) {
      if (trackState[t.id]?.active) s.add(t.bandKey);
    }
    return s;
  }, [catalog, trackState]);

  const activeTracks = useMemo(() => {
    return (catalog?.tracks || []).filter((t) => trackState[t.id]?.active);
  }, [catalog, trackState]);

  const notePatterns = useMemo(() => {
    const map = new Map<string, RollNoteBlock[]>();
    for (const t of activeTracks) {
      map.set(t.id, buildNotePattern(t.id, t.bandKey, t.pitchMode, loopBars));
    }
    return map;
  }, [activeTracks, loopBars]);

  // Keep gain nodes in sync when mute or volume moves while playing
  useEffect(() => {
    if (!engineRef.current?.isPlaying()) return;
    engineRef.current.updateMixParams(
      Object.entries(trackState).map(([id, st]) => ({
        id,
        muted: st.muted,
        volume: st.volume,
      })),
    );
  }, [trackState]);

  // Restart synced mix cleanly when active tracks / act / phase / tier changes during playback
  const restartPlaybackIfNeeded = async (nextMap: Record<string, TrackControlState>, a = act, p = phase, tr = tier) => {
    if (!catalog || !engineRef.current) return;
    const chosen: Array<{ track: MixerUnitTrack; muted: boolean; volume: number; stem: ReturnType<typeof resolveStemForTrack> }> = [];
    for (const track of catalog.tracks) {
      const st = nextMap[track.id];
      if (!st?.active) continue;
      const stem = resolveStemForTrack(track, a, p, tr);
      if (stem) {
        chosen.push({ track, muted: st.muted, volume: st.volume, stem });
      }
    }
    if (chosen.length === 0) {
      engineRef.current.stop();
      setIsPlaying(false);
      return;
    }
    setIsLoadingAudio(true);
    setAudioError('');
    try {
      await engineRef.current.startSynced(
        chosen as Array<{ track: MixerUnitTrack; muted: boolean; volume: number; stem: NonNullable<ReturnType<typeof resolveStemForTrack>> }>,
        loopSeconds,
      );
      setIsPlaying(true);
    } catch (e) {
      setAudioError(e instanceof Error ? e.message : '音频混音加载失败');
      setIsPlaying(false);
    } finally {
      setIsLoadingAudio(false);
    }
  };

  const togglePlay = () => {
    if (isPlaying) {
      engineRef.current?.stop();
      setIsPlaying(false);
      return;
    }
    void restartPlaybackIfNeeded(trackState);
  };

  const toggleBand = (bandKey: string) => {
    if (!catalog) return;
    const isCurrentlyOn = activeBandSet.has(bandKey);
    const next: Record<string, TrackControlState> = { ...trackState };
    for (const t of catalog.tracks) {
      if (t.bandKey === bandKey) {
        next[t.id] = { ...(next[t.id] || { muted: false, volume: 0.9 }), active: !isCurrentlyOn };
      }
    }
    setTrackState(next);
    if (isPlaying) {
      void restartPlaybackIfNeeded(next);
    }
  };

  const toggleTrackActive = (trackId: string) => {
    const cur = trackState[trackId] || { active: false, muted: false, volume: 0.9 };
    const next = { ...trackState, [trackId]: { ...cur, active: !cur.active } };
    setTrackState(next);
    if (isPlaying) {
      void restartPlaybackIfNeeded(next);
    }
  };

  // Smooth scrolling Canvas Piano Roll Visualizer
  useEffect(() => {
    let rafId = 0;
    const render = () => {
      const canvas = canvasRef.current;
      if (canvas) {
        const dpr = Math.min(2, window.devicePixelRatio || 1);
        const w = canvas.clientWidth || 640;
        const rowH = Math.max(46, Math.min(64, Math.floor(240 / Math.max(1, activeTracks.length))));
        const h = Math.max(130, activeTracks.length * rowH);
        if (canvas.width !== Math.floor(w * dpr) || canvas.height !== Math.floor(h * dpr)) {
          canvas.width = Math.floor(w * dpr);
          canvas.height = Math.floor(h * dpr);
        }
        const ctx = canvas.getContext('2d');
        if (ctx) {
          ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
          ctx.fillStyle = '#040c16';
          ctx.fillRect(0, 0, w, h);

          const elapsed = engineRef.current?.getCurrentElapsedSeconds() || 0;
          const totalBeats = loopBars * 4;
          const currentBeat = (elapsed * bpm) / 60;
          const pxPerBeat = 38;
          const playheadX = Math.floor(w * 0.28);

          // Bar gridlines
          const visibleStartBeat = Math.floor(currentBeat - playheadX / pxPerBeat) - 1;
          const visibleEndBeat = Math.ceil(currentBeat + (w - playheadX) / pxPerBeat) + 1;
          for (let b = visibleStartBeat; b <= visibleEndBeat; b++) {
            const x = playheadX + (b - currentBeat) * pxPerBeat;
            const isBar = ((b % 4) + 4) % 4 === 0;
            ctx.strokeStyle = isBar ? 'rgba(148,163,184,0.22)' : 'rgba(148,163,184,0.08)';
            ctx.beginPath();
            ctx.moveTo(x, 0);
            ctx.lineTo(x, h);
            ctx.stroke();
          }

          activeTracks.forEach((tr, rowIdx) => {
            const topY = rowIdx * rowH;
            ctx.strokeStyle = 'rgba(148,163,184,0.14)';
            ctx.beginPath();
            ctx.moveTo(0, topY + rowH);
            ctx.lineTo(w, topY + rowH);
            ctx.stroke();

            const notes = notePatterns.get(tr.id) || [];
            const laneH = (rowH - 12) / 5;
            const muted = trackState[tr.id]?.muted;
            ctx.globalAlpha = muted ? 0.32 : 1;

            for (const note of notes) {
              // Wrap seamlessly for visual scroll
              for (const offset of [0, totalBeats, -totalBeats]) {
                const startB = note.startBeat + offset;
                const x = playheadX + (startB - currentBeat) * pxPerBeat;
                const nw = Math.max(20, note.durationBeats * pxPerBeat - 4);
                if (x + nw < -20 || x > w + 20) continue;
                const lane = note.percussion ? (note.degree === 0 ? 1 : 3) : 4 - (note.degree % 5);
                const y = topY + 6 + lane * laneH;

                ctx.fillStyle = tr.accentHex || '#0AC8B9';
                ctx.beginPath();
                ctx.roundRect(x, y, nw, Math.max(12, laneH + 2), 4);
                ctx.fill();

                ctx.fillStyle = '#010A13';
                ctx.font = 'bold 10px Spiegel, sans-serif';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText(note.label, x + nw / 2, y + Math.max(12, laneH + 2) / 2);
              }
            }
            ctx.globalAlpha = 1;
          });

          // Glowing Playhead
          ctx.strokeStyle = '#0AC8B9';
          ctx.lineWidth = 2;
          ctx.beginPath();
          ctx.moveTo(playheadX, 0);
          ctx.lineTo(playheadX, h);
          ctx.stroke();
          ctx.lineWidth = 1;
        }
      }
      rafId = window.requestAnimationFrame(render);
    };
    rafId = window.requestAnimationFrame(render);
    return () => window.cancelAnimationFrame(rafId);
  }, [activeTracks, notePatterns, bpm, loopBars, trackState]);

  if (!catalog) {
    return <div className="skeleton-box" style={{ height: 320 }} />;
  }

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
      <div className="hx-card" style={{ padding: 16, display: 'flex', flexWrap: 'wrap', gap: 12, alignItems: 'center', justifyContent: 'space-between' }}>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center' }}>
          <button type="button" className="btn-primary" onClick={togglePlay} disabled={isLoadingAudio}>
            {isPlaying ? <Square size={15} /> : <Play size={15} />}
            {isLoadingAudio ? '加载音轨...' : isPlaying ? '停止混音' : '开始播放'}
          </button>

          <div className="segmented">
            {(['Act1', 'Act2'] as const).map((a) => (
              <button
                key={a}
                type="button"
                className={`seg-btn ${act === a ? 'active' : ''}`}
                onClick={() => {
                  setAct(a);
                  if (isPlaying) void restartPlaybackIfNeeded(trackState, a, phase, tier);
                }}
              >
                {a === 'Act1' ? '第一幕 · 94 BPM' : '第二幕 · 124 BPM'}
              </button>
            ))}
          </div>

          <div className="segmented">
            {(['Prep', 'Battle'] as const).map((p) => (
              <button
                key={p}
                type="button"
                className={`seg-btn ${phase === p ? 'active' : ''}`}
                onClick={() => {
                  setPhase(p);
                  if (isPlaying) void restartPlaybackIfNeeded(trackState, act, p, tier);
                }}
              >
                {p === 'Prep' ? '备战阶段' : '战斗高潮'}
              </button>
            ))}
          </div>

          <div className="segmented">
            {(['Bronze', 'Silver', 'Gold'] as const).map((tr) => (
              <button
                key={tr}
                type="button"
                className={`seg-btn ${tier === tr ? 'active' : ''}`}
                onClick={() => {
                  setTier(tr);
                  if (isPlaying) void restartPlaybackIfNeeded(trackState, act, phase, tr);
                }}
              >
                {tr === 'Bronze' ? '铜阶' : tr === 'Silver' ? '银阶' : '金阶'}
              </button>
            ))}
          </div>
        </div>

        <span className="pill accent tabular">{activeTracks.length} 条激活音轨</span>
      </div>

      {audioError && (
        <div style={{ color: 'var(--danger)', fontSize: 13 }}>{audioError}</div>
      )}

      <div className="hx-card" style={{ padding: 14 }}>
        <div style={{ fontWeight: 700, marginBottom: 10, fontSize: 13 }}>S19 音乐羁绊组合 (点击开启或关闭羁绊合奏)</div>
        <div className="trait-grid">
          {catalog.bands.map((b) => {
            const on = activeBandSet.has(b.bandKey);
            return (
              <button
                key={b.bandKey}
                type="button"
                className={`trait-chip ${on ? 'active' : ''}`}
                onClick={() => toggleBand(b.bandKey)}
              >
                <img src={assetUrl(b.traitIconUrl)} alt={b.traitNameZh} loading="lazy" />
                <span>{b.traitNameZh}</span>
              </button>
            );
          })}
        </div>
      </div>

      {activeTracks.length > 0 && (
        <div className="mixer-roll-wrap">
          <canvas ref={canvasRef} style={{ width: '100%', display: 'block' }} />
        </div>
      )}

      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        {activeTracks.map((tr) => {
          const st = trackState[tr.id] || { active: true, muted: false, volume: 0.9 };
          return (
            <div
              key={tr.id}
              className="hx-card"
              style={{ padding: '10px 14px', display: 'flex', flexWrap: 'wrap', gap: 12, alignItems: 'center', justifyContent: 'space-between' }}
            >
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <img src={assetUrl(tr.championIcon)} alt={tr.championName} style={{ width: 38, height: 38, borderRadius: 9 }} />
                <div>
                  <div style={{ fontWeight: 700 }}>{tr.championName} · {tr.traitNameZh}</div>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                    {tr.layerLabelZh} · {tr.instrumentZh}
                  </div>
                </div>
              </div>

              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <button
                  type="button"
                  className="btn-ghost"
                  onClick={() =>
                    setTrackState((prev) => ({
                      ...prev,
                      [tr.id]: { ...st, muted: !st.muted },
                    }))
                  }
                  aria-label={st.muted ? '取消静音' : '静音'}
                >
                  {st.muted ? <VolumeX size={16} /> : <Volume2 size={16} />}
                </button>
                <input
                  type="range"
                  min={0}
                  max={1.1}
                  step={0.05}
                  value={st.volume}
                  onChange={(e) =>
                    setTrackState((prev) => ({
                      ...prev,
                      [tr.id]: { ...st, volume: Number(e.target.value) },
                    }))
                  }
                  style={{ width: 92 }}
                  aria-label="音量"
                />
                <button
                  type="button"
                  className="btn-ghost"
                  onClick={() => toggleTrackActive(tr.id)}
                >
                  移除
                </button>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};

const QuotesPanel: React.FC<{ session: HolosSession | null }> = ({ session }) => {
  const [quotes, setQuotes] = useState<ChampionQuoteRecord[]>([]);
  const [champions, setChampions] = useState<QuoteChampionItem[]>([]);
  const [canEdit, setCanEdit] = useState(false);
  const [loading, setLoading] = useState(true);
  const [category, setCategory] = useState('全部');
  const [champFilter, setChampFilter] = useState('全部英雄');
  const [search, setSearch] = useState('');

  const [playingId, setPlayingId] = useState<string | null>(null);
  const audioElRef = useRef<HTMLAudioElement | null>(null);

  // Admin editor modal
  const [editorOpen, setEditorOpen] = useState(false);
  const [editId, setEditId] = useState<string | null>(null);
  const [editChampId, setEditChampId] = useState('103');
  const [editCategory, setEditCategory] = useState('选人语音');
  const [editAudioKind, setEditAudioKind] = useState('choose');
  const [editText, setEditText] = useState('');
  const [saving, setSaving] = useState(false);
  const [editError, setEditError] = useState('');

  const loadQuotes = () => {
    setLoading(true);
    api
      .quotesList(session?.accessToken)
      .then((res) => {
        setQuotes(res.items || []);
        setChampions(res.champions || []);
        setCanEdit(Boolean(res.canEdit));
      })
      .catch(() => undefined)
      .finally(() => setLoading(false));
  };

  useEffect(() => {
    loadQuotes();
    return () => {
      audioElRef.current?.pause();
    };
  }, [session?.accessToken]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return quotes.filter((item) => {
      if (category !== '全部' && item.category !== category) return false;
      if (champFilter !== '全部英雄' && item.championId !== champFilter) return false;
      if (!q) return true;
      return (
        item.championName.toLowerCase().includes(q) ||
        item.text.toLowerCase().includes(q)
      );
    });
  }, [quotes, category, champFilter, search]);

  const togglePlayQuote = (item: ChampionQuoteRecord) => {
    if (playingId === item.id) {
      audioElRef.current?.pause();
      setPlayingId(null);
      return;
    }
    audioElRef.current?.pause();
    const audio = new Audio(assetUrl(item.audioPath));
    audioElRef.current = audio;
    setPlayingId(item.id);
    audio.onended = () => setPlayingId(null);
    audio.onerror = () => setPlayingId(null);
    void audio.play().catch(() => setPlayingId(null));
  };

  const openCreateModal = () => {
    setEditId(null);
    setEditChampId(champions[0]?.championId || '103');
    setEditCategory('选人语音');
    setEditAudioKind('choose');
    setEditText('');
    setEditError('');
    setEditorOpen(true);
  };

  const openEditModal = (item: ChampionQuoteRecord) => {
    setEditId(item.id);
    setEditChampId(item.championId);
    setEditCategory(item.category || '选人语音');
    setEditAudioKind(item.audioKind || 'choose');
    setEditText(item.text);
    setEditError('');
    setEditorOpen(true);
  };

  const handleSaveQuote = async () => {
    if (!session?.accessToken) return;
    const ch = champions.find((c) => c.championId === editChampId);
    setSaving(true);
    setEditError('');
    try {
      const payload = {
        championId: editChampId,
        championAlias: ch?.alias,
        championName: ch?.nameZh,
        category: editCategory,
        audioKind: editAudioKind,
        text: editText.trim(),
      };
      if (editId) {
        await api.quoteUpdate(editId, payload, session.accessToken);
      } else {
        await api.quoteCreate(payload, session.accessToken);
      }
      setEditorOpen(false);
      loadQuotes();
    } catch (e) {
      setEditError(e instanceof Error ? e.message : '保存失败');
    } finally {
      setSaving(false);
    }
  };

  const handleDeleteQuote = async (id: string) => {
    if (!session?.accessToken) return;
    try {
      await api.quoteDelete(id, session.accessToken);
      loadQuotes();
    } catch {
      // ignore error
    }
  };

  return (
    <div>
      <div className="page-header">
        <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <h1 className="page-title">联盟语录集锦</h1>
          <span className="pill accent tabular">{filtered.length} 条</span>
        </div>
        {canEdit && (
          <button type="button" className="btn-primary" onClick={openCreateModal}>
            <Plus size={16} />
            新增语录
          </button>
        )}
      </div>

      <div className="hx-card" style={{ padding: '14px 16px', marginBottom: 14 }}>
        <div className="filter-bar" style={{ marginBottom: 0 }}>
          <div className="segmented">
            {['全部', '选人语音', '禁用语音', '经典台词'].map((cat) => (
              <button
                key={cat}
                type="button"
                className={`seg-btn ${category === cat ? 'active' : ''}`}
                onClick={() => setCategory(cat)}
              >
                {cat}
              </button>
            ))}
          </div>
          <select className="hx-select" value={champFilter} onChange={(e) => setChampFilter(e.target.value)} aria-label="按英雄筛选">
            <option value="全部英雄">全部英雄</option>
            {champions.map((c) => (
              <option key={c.championId} value={c.championId}>{c.nameZh}</option>
            ))}
          </select>
          <div style={{ position: 'relative', flex: '1 1 200px' }}>
            <Search size={15} style={{ position: 'absolute', left: 10, top: 10, color: 'var(--text-muted)' }} />
            <input
              className="hx-input"
              style={{ width: '100%', paddingLeft: 32 }}
              placeholder="搜索英雄或经典台词..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>
        </div>
      </div>

      {loading ? (
        <div className="skeleton-box" style={{ height: 240 }} />
      ) : (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          {filtered.map((q) => {
            const playing = playingId === q.id;
            return (
              <div
                key={q.id}
                className="hx-card"
                style={{ padding: 14, display: 'flex', flexWrap: 'wrap', gap: 14, alignItems: 'center', justifyContent: 'space-between' }}
              >
                <div style={{ display: 'flex', alignItems: 'center', gap: 12, flex: '1 1 260px' }}>
                  <img
                    src={assetUrl(q.iconUrl)}
                    alt={q.championName}
                    style={{ width: 48, height: 48, borderRadius: 10, border: '1px solid var(--border-accent)', flexShrink: 0 }}
                    loading="lazy"
                  />
                  <div>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                      <strong style={{ fontSize: 15 }}>{q.championName}</strong>
                      <span className="pill">{q.category}</span>
                    </div>
                    <div style={{ marginTop: 4, color: 'var(--text-primary)', fontSize: 14 }}>
                      “{q.text}”
                    </div>
                  </div>
                </div>

                <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <button type="button" className="btn-primary" onClick={() => togglePlayQuote(q)}>
                    {playing ? <Square size={14} /> : <Volume2 size={15} />}
                    {playing ? '停止' : '播放语音'}
                  </button>
                  {canEdit && (
                    <>
                      <button type="button" className="btn-ghost" onClick={() => openEditModal(q)} aria-label="编辑">
                        <Edit3 size={15} />
                      </button>
                      <button type="button" className="btn-danger" onClick={() => void handleDeleteQuote(q.id)} aria-label="删除">
                        <Trash2 size={15} />
                      </button>
                    </>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}

      {editorOpen && canEdit && (
        <div className="modal-backdrop" onClick={() => setEditorOpen(false)}>
          <div className="modal-panel" style={{ width: 'min(520px, 100%)' }} onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 14 }}>
              <h2 style={{ margin: 0, fontFamily: 'var(--font-display)', fontSize: 19 }}>
                {editId ? '编辑英雄语录' : '新增英雄语录'}
              </h2>
              <button type="button" className="btn-ghost" onClick={() => setEditorOpen(false)}><X size={18} /></button>
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
              <select className="hx-select" value={editChampId} onChange={(e) => setEditChampId(e.target.value)}>
                {champions.map((c) => (
                  <option key={c.championId} value={c.championId}>{c.nameZh}</option>
                ))}
              </select>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10 }}>
                <select className="hx-select" value={editCategory} onChange={(e) => setEditCategory(e.target.value)}>
                  <option value="选人语音">选人语音</option>
                  <option value="禁用语音">禁用语音</option>
                  <option value="经典台词">经典台词</option>
                </select>
                <select className="hx-select" value={editAudioKind} onChange={(e) => setEditAudioKind(e.target.value)}>
                  <option value="choose">选人语音流</option>
                  <option value="ban">禁用语音流</option>
                </select>
              </div>
              <textarea
                className="hx-textarea"
                rows={4}
                value={editText}
                onChange={(e) => setEditText(e.target.value)}
                placeholder="输入台词文本内容..."
              />
              {editError && <div style={{ color: 'var(--danger)', fontSize: 13 }}>{editError}</div>}
              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 10 }}>
                <button type="button" className="btn-ghost" onClick={() => setEditorOpen(false)}>取消</button>
                <button type="button" className="btn-primary" onClick={() => void handleSaveQuote()} disabled={saving}>
                  {saving ? '保存中...' : '保存至服务器'}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
