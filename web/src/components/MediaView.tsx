import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Film, Play, Search, X } from 'lucide-react';
import { api, assetUrl } from '../api';
import type { MediaPrepareResponse, MediaVideoEntry } from '../types';

function formatDuration(sec: number): string {
  if (!sec || sec <= 0) return 'CG';
  const m = Math.floor(sec / 60);
  const s = sec % 60;
  return `${m}:${String(s).padStart(2, '0')}`;
}

function getClientId(): string {
  const key = 'rv_media_client_id';
  try {
    let id = localStorage.getItem(key);
    if (!id) {
      id = `web_${Math.random().toString(36).slice(2, 10)}`;
      localStorage.setItem(key, id);
    }
    return id;
  } catch {
    return 'web_guest';
  }
}

export const MediaView: React.FC = () => {
  const [videos, setVideos] = useState<MediaVideoEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [category, setCategory] = useState('全部');
  const [query, setQuery] = useState('');

  const [activeVideo, setActiveVideo] = useState<MediaVideoEntry | null>(null);
  const [prepState, setPrepState] = useState<MediaPrepareResponse | null>(null);
  const [prepError, setPrepError] = useState('');
  const clientIdRef = useRef(getClientId());

  useEffect(() => {
    let alive = true;
    api
      .mediaVideos()
      .then((res) => {
        if (alive) setVideos(res.items || []);
      })
      .catch(() => undefined)
      .finally(() => {
        if (alive) setLoading(false);
      });
    return () => {
      alive = false;
    };
  }, []);

  const categories = useMemo(() => {
    const set = new Set<string>(['全部']);
    for (const v of videos) {
      if (v.category_zh) set.add(v.category_zh);
    }
    return Array.from(set);
  }, [videos]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return videos.filter((v) => {
      if (category !== '全部' && v.category_zh !== category) return false;
      if (!q) return true;
      return (
        v.title_zh.toLowerCase().includes(q) ||
        v.title_en.toLowerCase().includes(q) ||
        v.category_zh.toLowerCase().includes(q)
      );
    });
  }, [videos, category, query]);

  useEffect(() => {
    if (!activeVideo) return;
    const vid = activeVideo.id;
    const cid = clientIdRef.current;
    let alive = true;
    let pollTimer: number | undefined;
    let hbTimer: number | undefined;

    setPrepError('');
    setPrepState({ id: vid, status: 'downloading', progress: 5, message: '正在连接视频流缓存节点...' });

    api
      .mediaPrepare(vid, cid)
      .then((res) => {
        if (!alive) return;
        setPrepState(res);
      })
      .catch((e) => {
        if (alive) setPrepError(e instanceof Error ? e.message : '准备影片失败');
      });

    pollTimer = window.setInterval(() => {
      api
        .mediaStatus(vid)
        .then((st) => {
          if (!alive) return;
          setPrepState(st);
          if (st.status === 'ready' || st.status === 'error') {
            window.clearInterval(pollTimer);
            if (st.status === 'error' && st.message) {
              setPrepError(st.message);
            }
          }
        })
        .catch(() => undefined);
    }, 1200);

    hbTimer = window.setInterval(() => {
      void api.mediaHeartbeat(vid, cid).catch(() => undefined);
    }, 28_000);

    return () => {
      alive = false;
      if (pollTimer) window.clearInterval(pollTimer);
      if (hbTimer) window.clearInterval(hbTimer);
      void api.mediaClose(vid, cid).catch(() => undefined);
    };
  }, [activeVideo]);

  return (
    <div>
      <div className="page-header">
        <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <h1 className="page-title">官方 CG 影院</h1>
          <span className="pill accent tabular">{videos.length} 部动画档案</span>
        </div>
      </div>

      <div className="hx-card" style={{ padding: '14px 16px', marginBottom: 16 }}>
        <div className="filter-bar" style={{ marginBottom: 0 }}>
          <div className="segmented">
            {categories.map((cat) => (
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
          <div style={{ position: 'relative', flex: '1 1 200px' }}>
            <Search size={15} style={{ position: 'absolute', left: 10, top: 10, color: 'var(--text-muted)' }} />
            <input
              className="hx-input"
              style={{ width: '100%', paddingLeft: 32 }}
              placeholder="搜索官方 CG 标题..."
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />
          </div>
        </div>
      </div>

      {loading ? (
        <div className="cards-grid-3">
          {[1, 2, 3, 4, 5, 6].map((n) => (
            <div key={n} className="skeleton-box" style={{ height: 210 }} />
          ))}
        </div>
      ) : (
        <div className="cards-grid-3">
          {filtered.map((v) => (
            <div key={v.id} className="media-card" onClick={() => setActiveVideo(v)}>
              <div className="media-thumb">
                <img src={assetUrl(v.cover_url)} alt={v.title_zh} loading="lazy" />
                <span className="media-duration tabular">{formatDuration(v.duration_sec)}</span>
              </div>
              <div style={{ padding: 12, display: 'flex', flexDirection: 'column', gap: 6, flex: 1 }}>
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 6 }}>
                  <span className="pill accent">{v.category_zh || '官方 CG'}</span>
                  <span style={{ fontSize: 11, color: 'var(--text-muted)' }} className="tabular">
                    {v.published_at?.slice(0, 10)}
                  </span>
                </div>
                <div style={{ fontWeight: 700, fontSize: 14, lineHeight: 1.4 }}>{v.title_zh}</div>
                {v.title_en && (
                  <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>{v.title_en}</div>
                )}
              </div>
            </div>
          ))}
        </div>
      )}

      {activeVideo && (
        <div className="modal-backdrop" onClick={() => setActiveVideo(null)}>
          <div className="modal-panel" onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, marginBottom: 14 }}>
              <div>
                <h2 style={{ margin: 0, fontFamily: 'var(--font-display)', fontSize: 19 }}>
                  {activeVideo.title_zh}
                </h2>
                <div style={{ fontSize: 12, color: 'var(--text-muted)', marginTop: 2 }}>
                  {activeVideo.category_zh} · {activeVideo.published_at?.slice(0, 10)}
                </div>
              </div>
              <button type="button" className="btn-ghost" onClick={() => setActiveVideo(null)} aria-label="关闭播放器">
                <X size={18} />
              </button>
            </div>

            {prepError ? (
              <div className="hx-card-alt" style={{ padding: 24, textAlign: 'center', color: 'var(--danger)' }}>
                {prepError}
              </div>
            ) : prepState?.status === 'ready' && prepState.stream_url ? (
              <video
                src={assetUrl(prepState.stream_url)}
                controls
                autoPlay
                playsInline
                style={{ width: '100%', borderRadius: 10, background: '#000', maxHeight: '68dvh' }}
              />
            ) : (
              <div className="hx-card-alt" style={{ padding: 28, display: 'flex', flexDirection: 'column', gap: 12, alignItems: 'center' }}>
                <Film size={30} color="var(--accent)" />
                <div style={{ fontWeight: 600 }}>
                  {prepState?.message || '正在服务器拉取最高清晰度片源...'}
                </div>
                <div style={{ width: 'min(420px, 100%)', height: 8, background: 'var(--bg-canvas)', borderRadius: 99, overflow: 'hidden' }}>
                  <div
                    style={{
                      width: `${Math.min(100, Math.max(8, prepState?.progress || 10))}%`,
                      height: '100%',
                      background: 'linear-gradient(90deg, var(--accent), var(--blue-accent))',
                      transition: 'width 0.3s ease',
                    }}
                  />
                </div>
                <div className="tabular" style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                  {(prepState?.progress || 0).toFixed(0)}%
                </div>
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
