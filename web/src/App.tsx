import React, { useEffect, useState } from 'react';
import {
  BarChart3,
  Film,
  LogIn,
  LogOut,
  Moon,
  Sun,
  Trophy,
  Wrench,
} from 'lucide-react';
import { api } from './api';
import {
  finishHolosCallbackIfPresent,
  readStoredSession,
  saveStoredSession,
  startHolosLogin,
  type HolosSession,
} from './holosAuth';
import { MetaView, type MetaNavigationRequest } from './components/MetaView';
import { EsportsView } from './components/EsportsView';
import { MediaView } from './components/MediaView';
import { ToolsView } from './components/ToolsView';
import type { AppTab } from './types';

const NAV_ITEMS: Array<{ id: AppTab; label: string; icon: React.ReactNode }> = [
  { id: 'meta', label: '数据', icon: <BarChart3 size={19} /> },
  { id: 'esports', label: '赛事', icon: <Trophy size={19} /> },
  { id: 'media', label: '影片', icon: <Film size={19} /> },
  { id: 'tools', label: '工具', icon: <Wrench size={19} /> },
];

export const App: React.FC = () => {
  const [tab, setTab] = useState<AppTab>('meta');
  const [theme, setTheme] = useState<'dark' | 'light'>(() => {
    try {
      return localStorage.getItem('rv_theme') === 'light' ? 'light' : 'dark';
    } catch {
      return 'dark';
    }
  });
  const [session, setSession] = useState<HolosSession | null>(() => readStoredSession());
  const [authMsg, setAuthMsg] = useState('');
  const [metaNav, setMetaNav] = useState<MetaNavigationRequest | null>(null);

  useEffect(() => {
    document.documentElement.setAttribute('data-theme', theme);
    try {
      localStorage.setItem('rv_theme', theme);
    } catch {
      // ignore storage failure
    }
  }, [theme]);

  useEffect(() => {
    void finishHolosCallbackIfPresent()
      .then((loggedIn) => {
        if (loggedIn) setSession(loggedIn);
      })
      .catch((e) => {
        setAuthMsg(e instanceof Error ? e.message : 'Holos 登录失败');
      });

    // Listen for Android native PKCE callback events
    const onNativeToken = (ev: Event) => {
      const detail = (ev as CustomEvent<HolosSession>).detail;
      if (detail?.accessToken) {
        saveStoredSession(detail);
        setSession(detail);
      }
    };
    window.addEventListener('rv-holos-token', onNativeToken);

    // Refresh existing session admin status on mount
    if (session?.accessToken) {
      api
        .authMe(session.accessToken)
        .then((me) => {
          const updated: HolosSession = {
            accessToken: session.accessToken,
            sub: me.sub,
            username: me.username,
            isAdmin: me.isAdmin,
            role: me.role,
          };
          saveStoredSession(updated);
          setSession(updated);
        })
        .catch(() => {
          saveStoredSession(null);
          setSession(null);
        });
    }

    return () => {
      window.removeEventListener('rv-holos-token', onNativeToken);
    };
  }, []);

  const handleLogout = () => {
    saveStoredSession(null);
    setSession(null);
  };

  const handleOpenChampion = (key: string) => {
    setTab('meta');
    setMetaNav({ game: 'lol', lolTab: 'tierlist', championKey: key, nonce: Date.now() });
  };

  const handleLookupSummoner = (region: string, riotId: string) => {
    setTab('meta');
    setMetaNav({ game: 'lol', lolTab: 'summoner', summonerRegion: region, summonerRiotId: riotId, nonce: Date.now() });
  };

  return (
    <div className="app-shell">
      {/* Desktop Left Navigation Rail */}
      <aside className="left-rail">
        <div className="brand-lockup">
          <img src="./icon-256.png" alt="符文藏馆" />
          <div>
            <div className="brand-name">符文藏馆</div>
            <div className="brand-sub">RuneterraVault · v1.0.1</div>
          </div>
        </div>

        <nav className="rail-nav" aria-label="主导航">
          {NAV_ITEMS.map((item) => (
            <button
              key={item.id}
              type="button"
              className={`rail-btn ${tab === item.id ? 'active' : ''}`}
              onClick={() => setTab(item.id)}
            >
              {item.icon}
              <span>{item.label}</span>
            </button>
          ))}
        </nav>

        <div className="rail-footer">
          <button
            type="button"
            className="btn-ghost"
            style={{ width: '100%', justifyContent: 'flex-start' }}
            onClick={() => setTheme((prev) => (prev === 'dark' ? 'light' : 'dark'))}
          >
            {theme === 'dark' ? <Sun size={16} /> : <Moon size={16} />}
            {theme === 'dark' ? '浅色皮肤' : '深色皮肤'}
          </button>

          {session ? (
            <div className="account-pill">
              <div style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                <div style={{ fontWeight: 700 }}>{session.username}</div>
                {session.isAdmin && <div style={{ fontSize: 10, color: 'var(--accent)' }}>Holos 管理员</div>}
              </div>
              <button type="button" className="btn-ghost" style={{ padding: '4px 8px' }} onClick={handleLogout} title="退出登录">
                <LogOut size={14} />
              </button>
            </div>
          ) : (
            <button type="button" className="btn-primary" style={{ width: '100%' }} onClick={() => void startHolosLogin()}>
              <LogIn size={16} />
              Holos 账号登录
            </button>
          )}
        </div>
      </aside>

      {/* Mobile Header */}
      <header className="mobile-topbar">
        <div style={{ display: 'flex', alignItems: 'center', gap: 9 }}>
          <img src="./icon-256.png" alt="符文藏馆" style={{ width: 30, height: 30, borderRadius: 8, border: '1px solid var(--border-accent)' }} />
          <span style={{ fontFamily: 'var(--font-display)', fontWeight: 700, fontSize: 16 }}>符文藏馆</span>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <button
            type="button"
            className="btn-ghost"
            style={{ padding: '6px 9px' }}
            onClick={() => setTheme((prev) => (prev === 'dark' ? 'light' : 'dark'))}
            aria-label="切换主题"
          >
            {theme === 'dark' ? <Sun size={16} /> : <Moon size={16} />}
          </button>
          {session ? (
            <button type="button" className="btn-ghost" style={{ padding: '5px 10px', fontSize: 12 }} onClick={handleLogout}>
              {session.username}
            </button>
          ) : (
            <button type="button" className="btn-primary" style={{ padding: '5px 10px', fontSize: 12 }} onClick={() => void startHolosLogin()}>
              登录
            </button>
          )}
        </div>
      </header>

      {/* Active Workspace */}
      <main className="main-stage">
        {authMsg && (
          <div className="hx-card" style={{ padding: '10px 14px', marginBottom: 14, color: 'var(--danger)', display: 'flex', justifyContent: 'space-between' }}>
            <span>{authMsg}</span>
            <button type="button" className="btn-ghost" style={{ padding: '2px 8px' }} onClick={() => setAuthMsg('')}>关闭</button>
          </div>
        )}
        {tab === 'meta' && <MetaView navRequest={metaNav} />}
        {tab === 'esports' && (
          <EsportsView
            onOpenChampion={handleOpenChampion}
            onLookupSummoner={handleLookupSummoner}
          />
        )}
        {tab === 'media' && <MediaView />}
        {tab === 'tools' && <ToolsView session={session} />}
      </main>

      {/* Mobile Bottom Tab Bar */}
      <nav className="mobile-bottombar" aria-label="移动端主导航">
        {NAV_ITEMS.map((item) => (
          <button
            key={item.id}
            type="button"
            className={`bottom-tab-btn ${tab === item.id ? 'active' : ''}`}
            onClick={() => setTab(item.id)}
          >
            {item.icon}
            <span>{item.label}</span>
          </button>
        ))}
      </nav>
    </div>
  );
};
