import { assetUrl } from '../api';
import type { MixerUnitTrack, StemVariant } from '../types';

export interface RollNoteBlock {
  startBeat: number;
  durationBeats: number;
  degree: number;
  label: string;
  passing: boolean;
  percussion: boolean;
}

const PENTATONIC = ['羽', '宫', '商', '角', '徵'];
const GUOFENG_PASS = ['D#', 'F', 'F#', 'C#', 'G#', 'B'];
const WESTERN = ['C', 'D', 'E', 'G', 'A'];
const WESTERN_PASS = ['C#', 'D#', 'F#', 'G#', 'Bb'];

function seededRng(seedStr: string): () => number {
  let h = 2166136261;
  for (let i = 0; i < seedStr.length; i++) {
    h ^= seedStr.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  let state = (h >>> 0) || 1901;
  return () => {
    state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
    return state / 4294967296;
  };
}

export function buildNotePattern(
  trackId: string,
  bandKey: string,
  pitchMode: string,
  loopBars = 32,
): RollNoteBlock[] {
  const totalBeats = Math.max(16, loopBars * 4);
  const rng = seededRng(`${bandKey}:${trackId}`);
  const isGuofeng = bandKey.toLowerCase() === 'guofeng';
  const scale = isGuofeng ? PENTATONIC : WESTERN;
  const passing = isGuofeng ? GUOFENG_PASS : WESTERN_PASS;
  const out: RollNoteBlock[] = [];

  if (pitchMode === 'percussion') {
    for (let beat = 0; beat < totalBeats; beat++) {
      const barStart = beat % 4 === 0;
      const beat3 = beat % 4 === 2;
      out.push({ startBeat: beat, durationBeats: 0.4, degree: 0, label: '◇', passing: false, percussion: true });
      if (rng() > 0.25) {
        out.push({ startBeat: beat + 0.5, durationBeats: 0.4, degree: 0, label: '◇', passing: false, percussion: true });
      }
      if (barStart || (beat3 && rng() > 0.25) || (beat % 8 === 7 && rng() > 0.4)) {
        out.push({ startBeat: beat, durationBeats: 0.5, degree: 1, label: '●', passing: false, percussion: true });
      }
    }
    return out;
  }

  if (pitchMode === 'bass') {
    let cur = 0;
    while (cur < totalBeats - 1) {
      const deg = Math.floor(rng() * 5);
      const sustain = cur % 4 === 0;
      const dur = sustain ? 3.5 : 1.5;
      const isPass = !sustain && rng() < 0.28;
      const label = isPass ? passing[Math.floor(rng() * passing.length)] : scale[deg];
      out.push({ startBeat: cur, durationBeats: dur, degree: deg, label, passing: isPass, percussion: false });
      cur += sustain ? 4 : 2;
    }
    return out;
  }

  const isChord = trackId.toLowerCase().includes('chord');
  const step = isChord ? 1.0 : 1.5;
  let b = 0;
  while (b < totalBeats - 0.5) {
    if (rng() < (isChord ? 0.88 : 0.78)) {
      const deg = Math.floor(rng() * 5);
      const isPass = rng() < 0.14;
      const label = isPass ? passing[Math.floor(rng() * passing.length)] : scale[deg];
      const dur = rng() < 0.35 ? 2.5 : 1.0;
      out.push({ startBeat: b, durationBeats: dur, degree: deg, label, passing: isPass, percussion: false });
      if (isChord && rng() < 0.55) {
        const harm = (deg + 2) % 5;
        out.push({ startBeat: b + 0.5, durationBeats: 1.5, degree: harm, label: scale[harm], passing: false, percussion: false });
      }
    }
    b += step;
  }
  return out;
}

export function resolveStemForTrack(
  track: MixerUnitTrack,
  act: string,
  phase: string,
  tier: string,
): StemVariant | null {
  const stems = track.stems || [];
  if (stems.length === 0) return null;
  const eq = (a?: string, b?: string) => (a || '').toLowerCase() === (b || '').toLowerCase();
  return (
    stems.find((s) => eq(s.act, act) && eq(s.phase, phase) && eq(s.tier, tier)) ||
    stems.find((s) => eq(s.act, act) && eq(s.phase, phase)) ||
    stems.find((s) => eq(s.act, act) && eq(s.tier, tier)) ||
    stems.find((s) => eq(s.act, act)) ||
    stems.find((s) => eq(s.phase, phase)) ||
    stems[0]
  );
}

interface ActiveNode {
  source: AudioBufferSourceNode;
  gain: GainNode;
}

export class S19WebAudioEngine {
  private ctx: AudioContext | null = null;
  private bufferCache = new Map<string, AudioBuffer>();
  private loadingMap = new Map<string, Promise<AudioBuffer>>();
  private activeNodes = new Map<string, ActiveNode>();
  private startedAt = 0;
  private loopDuration = 81.7;
  private playing = false;

  private ensureContext(): AudioContext {
    if (!this.ctx) {
      const AudioCtx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      this.ctx = new AudioCtx();
    }
    if (this.ctx.state === 'suspended') {
      void this.ctx.resume();
    }
    return this.ctx;
  }

  private async loadBuffer(path: string): Promise<AudioBuffer> {
    const url = assetUrl(path);
    const cached = this.bufferCache.get(url);
    if (cached) return cached;
    const pending = this.loadingMap.get(url);
    if (pending) return pending;

    const job = (async () => {
      const resp = await fetch(url);
      if (!resp.ok) throw new Error(`音频分轨读取失败 (${resp.status})`);
      const arr = await resp.arrayBuffer();
      const ctx = this.ensureContext();
      const decoded = await ctx.decodeAudioData(arr);
      this.bufferCache.set(url, decoded);
      this.loadingMap.delete(url);
      return decoded;
    })();

    this.loadingMap.set(url, job);
    return job;
  }

  public isPlaying(): boolean {
    return this.playing;
  }

  public getCurrentElapsedSeconds(): number {
    if (!this.playing || !this.ctx) return 0;
    const raw = this.ctx.currentTime - this.startedAt;
    if (raw <= 0) return 0;
    return this.loopDuration > 0 ? raw % this.loopDuration : raw;
  }

  public stop(): void {
    for (const node of this.activeNodes.values()) {
      try {
        node.source.stop();
        node.source.disconnect();
        node.gain.disconnect();
      } catch {
        // already stopped
      }
    }
    this.activeNodes.clear();
    this.playing = false;
  }

  public updateMixParams(
    tracks: Array<{ id: string; muted: boolean; volume: number }>,
  ): void {
    const ctx = this.ctx;
    if (!ctx) return;
    for (const t of tracks) {
      const n = this.activeNodes.get(t.id);
      if (!n) continue;
      const target = t.muted ? 0 : Math.max(0, Math.min(1.2, t.volume));
      n.gain.gain.setTargetAtTime(target, ctx.currentTime, 0.03);
    }
  }

  public async startSynced(
    activeTracks: Array<{
      track: MixerUnitTrack;
      muted: boolean;
      volume: number;
      stem: StemVariant;
    }>,
    loopSeconds: number,
  ): Promise<void> {
    this.stop();
    if (activeTracks.length === 0) return;

    const ctx = this.ensureContext();
    const loaded = await Promise.all(
      activeTracks.map(async (entry) => ({
        ...entry,
        buffer: await this.loadBuffer(entry.stem.audioPath),
      })),
    );

    const startTime = ctx.currentTime + 0.06;
    this.startedAt = startTime;
    this.loopDuration = loopSeconds > 1 ? loopSeconds : loaded[0].buffer.duration;

    for (const entry of loaded) {
      const source = ctx.createBufferSource();
      source.buffer = entry.buffer;
      source.loop = true;
      const gain = ctx.createGain();
      gain.gain.setValueAtTime(entry.muted ? 0 : entry.volume, startTime);
      source.connect(gain);
      gain.connect(ctx.destination);
      source.start(startTime);
      this.activeNodes.set(entry.track.id, { source, gain });
    }
    this.playing = true;
  }

  public dispose(): void {
    this.stop();
    if (this.ctx) {
      void this.ctx.close();
      this.ctx = null;
    }
  }
}
