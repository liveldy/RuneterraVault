using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;

namespace RuneterraVault.Modules.Tools.Services;

/// <summary>
/// Sample-synchronized multi-stem Vorbis (.ogg) audio mixer built on NAudio.
/// Keeps every active trait/champion stem beat-locked to one shared master loop clock
/// and falls back cleanly to a software master clock on headless/no-audio machines.
/// </summary>
public sealed class S19AudioMixerEngine : IDisposable
{
    private const int SampleRate = 44100;
    private const int Channels = 2;

    private readonly object _lock = new();
    private WaveOut? _waveOut;
    private MixingSampleProvider? _mixer;
    private MasterClockSampleProvider? _masterClock;
    private readonly Dictionary<string, LoadedStemTrack> _tracks = new(StringComparer.OrdinalIgnoreCase);

    private double _loopSeconds = 81.702;
    private float _masterVolume = 0.85f;
    private bool _isPlaying;
    private bool _hardwareActive;
    private DateTime _softClockLastUtc = DateTime.UtcNow;
    private double _softPositionSec;
    private bool _disposed;

    public bool IsPlaying
    {
        get { lock (_lock) return _isPlaying; }
    }

    public double LoopSeconds
    {
        get { lock (_lock) return _loopSeconds; }
        set { lock (_lock) _loopSeconds = Math.Max(8.0, value); }
    }

    public float MasterVolume
    {
        get { lock (_lock) return _masterVolume; }
        set
        {
            lock (_lock)
            {
                _masterVolume = Math.Clamp(value, 0f, 1.5f);
                UpdateAllTrackVolumesLocked();
            }
        }
    }

    public double CurrentPositionSeconds
    {
        get
        {
            lock (_lock)
            {
                if (_isPlaying && !_hardwareActive)
                {
                    var now = DateTime.UtcNow;
                    _softPositionSec = (_softPositionSec + (now - _softClockLastUtc).TotalSeconds) % _loopSeconds;
                    _softClockLastUtc = now;
                }
                else if (_masterClock is not null && _hardwareActive)
                {
                    _softPositionSec = _masterClock.CurrentLoopSeconds;
                }
                return _softPositionSec;
            }
        }
    }

    public double CurrentPeakLevel { get; private set; }

    public double GetTrackPeak(string trackId)
    {
        lock (_lock)
            return _tracks.TryGetValue(trackId, out var t) ? t.PeakLevel : 0;
    }

    public void EnsureInitialized()
    {
        lock (_lock)
        {
            if (_disposed || _mixer is not null) return;
            var fmt = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
            _mixer = new MixingSampleProvider(fmt) { ReadFully = true };
            _masterClock = new MasterClockSampleProvider(_mixer, () => LoopSeconds, lvl => CurrentPeakLevel = lvl);

            try
            {
                _waveOut = new WaveOut();
                _waveOut.Init(_masterClock);
                _hardwareActive = true;
            }
            catch
            {
                // Headless runner or missing audio driver: preserve smooth software timeline clock
                _waveOut?.Dispose();
                _waveOut = null;
                _hardwareActive = false;
            }
        }
    }

    public void SetTrackStem(string trackId, string? oggFilePath, bool active, bool muted, float gain)
    {
        lock (_lock)
        {
            if (_disposed) return;
            EnsureInitialized();

            if (_tracks.TryGetValue(trackId, out var existing))
            {
                if (!string.IsNullOrWhiteSpace(oggFilePath) &&
                    string.Equals(existing.FilePath, oggFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    existing.Active = active;
                    existing.Muted = muted;
                    existing.Gain = gain;
                    existing.VolumeProvider.Volume = ComputeTargetVolume(active, muted, gain);
                    if (active && !muted)
                        existing.SeekToSeconds(_softPositionSec);
                    return;
                }

                _mixer?.RemoveMixerInput(existing.VolumeProvider);
                existing.Dispose();
                _tracks.Remove(trackId);
            }

            if (string.IsNullOrWhiteSpace(oggFilePath) || !File.Exists(oggFilePath))
                return;

            try
            {
                var vorbis = new VorbisReader(oggFilePath!);
                var vLoop = new NVorbisLoopSampleProvider(vorbis, () => _loopSeconds);
                ISampleProvider sample = vLoop;
                if (vLoop.WaveFormat.Channels == 1)
                    sample = new MonoToStereoSampleProvider(sample);
                if (sample.WaveFormat.SampleRate != SampleRate)
                    sample = new WdlResamplingSampleProvider(sample, SampleRate);

                vLoop.SeekSeconds(_softPositionSec);

                var peak = new TrackPeakMeterProvider(sample);
                var vol = new VolumeSampleProvider(peak)
                {
                    Volume = ComputeTargetVolume(active, muted, gain)
                };

                var entry = new LoadedStemTrack(trackId, oggFilePath!, vorbis, vLoop, peak, vol)
                {
                    Active = active,
                    Muted = muted,
                    Gain = gain
                };
                _tracks[trackId] = entry;
                _mixer?.AddMixerInput(vol);
            }
            catch
            {
                // Corrupt or unreadable temporary stem file: ignore gracefully
            }
        }
    }

    public void UpdateTrackMix(string trackId, bool active, bool muted, float gain)
    {
        lock (_lock)
        {
            if (_tracks.TryGetValue(trackId, out var entry))
            {
                entry.Active = active;
                entry.Muted = muted;
                entry.Gain = gain;
                entry.VolumeProvider.Volume = ComputeTargetVolume(active, muted, gain);
            }
        }
    }

    public void Play()
    {
        lock (_lock)
        {
            if (_disposed) return;
            EnsureInitialized();
            _softClockLastUtc = DateTime.UtcNow;
            if (_isPlaying) return;
            _isPlaying = true;
            foreach (var t in _tracks.Values)
                t.SeekToSeconds(_softPositionSec);
            if (_hardwareActive)
            {
                try { _waveOut?.Play(); }
                catch { _hardwareActive = false; }
            }
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (!_isPlaying) return;
            _ = CurrentPositionSeconds;
            _isPlaying = false;
            try { _waveOut?.Pause(); } catch { }
            CurrentPeakLevel = 0;
        }
    }

    public void Seek(double seconds)
    {
        lock (_lock)
        {
            _softPositionSec = Math.Clamp(seconds, 0, Math.Max(0.1, _loopSeconds - 0.01));
            _softClockLastUtc = DateTime.UtcNow;
            _masterClock?.SetPositionSeconds(_softPositionSec);
            foreach (var t in _tracks.Values)
                t.SeekToSeconds(_softPositionSec);
        }
    }

    public void ClearAllTracks()
    {
        lock (_lock)
        {
            foreach (var t in _tracks.Values)
            {
                _mixer?.RemoveMixerInput(t.VolumeProvider);
                t.Dispose();
            }
            _tracks.Clear();
        }
    }

    private float ComputeTargetVolume(bool active, bool muted, float gain) =>
        active && !muted ? Math.Clamp(gain * _masterVolume, 0f, 1.8f) : 0f;

    private void UpdateAllTrackVolumesLocked()
    {
        foreach (var t in _tracks.Values)
            t.VolumeProvider.Volume = ComputeTargetVolume(t.Active, t.Muted, t.Gain);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _isPlaying = false;
            ClearAllTracks();
            try { _waveOut?.Stop(); } catch { }
            _waveOut?.Dispose();
            _waveOut = null;
        }
    }

    private sealed class LoadedStemTrack : IDisposable
    {
        public string TrackId { get; }
        public string FilePath { get; }
        public bool Active { get; set; }
        public bool Muted { get; set; }
        public float Gain { get; set; } = 1f;
        public VorbisReader Reader { get; }
        public NVorbisLoopSampleProvider Looper { get; }
        public TrackPeakMeterProvider Peak { get; }
        public VolumeSampleProvider VolumeProvider { get; }
        public double PeakLevel => Active && !Muted ? Peak.Peak : 0;

        public LoadedStemTrack(string id, string path, VorbisReader reader, NVorbisLoopSampleProvider looper, TrackPeakMeterProvider peak, VolumeSampleProvider vol)
        {
            TrackId = id;
            FilePath = path;
            Reader = reader;
            Looper = looper;
            Peak = peak;
            VolumeProvider = vol;
        }

        public void SeekToSeconds(double sec) => Looper.SeekSeconds(sec);

        public void Dispose() => Reader.Dispose();
    }

    private sealed class MasterClockSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _inner;
        private readonly Func<double> _loopLenProvider;
        private readonly Action<double> _onPeak;
        private long _samplesPlayed;

        public MasterClockSampleProvider(ISampleProvider inner, Func<double> loopLenProvider, Action<double> onPeak)
        {
            _inner = inner;
            _loopLenProvider = loopLenProvider;
            _onPeak = onPeak;
        }

        public WaveFormat WaveFormat => _inner.WaveFormat;

        public double CurrentLoopSeconds
        {
            get
            {
                var loop = Math.Max(1.0, _loopLenProvider());
                var sec = Interlocked.Read(ref _samplesPlayed) / (double)(SampleRate * Channels);
                return sec % loop;
            }
        }

        public void SetPositionSeconds(double sec)
        {
            var s = (long)(Math.Max(0, sec) * SampleRate * Channels);
            Interlocked.Exchange(ref _samplesPlayed, s);
        }

        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            int n = _inner.Read(buffer);
            var loopSamples = (long)(Math.Max(1.0, _loopLenProvider()) * SampleRate * Channels);
            var cur = Interlocked.Add(ref _samplesPlayed, n);
            if (cur >= loopSamples && loopSamples > 0)
                Interlocked.Exchange(ref _samplesPlayed, cur % loopSamples);

            float max = 0;
            for (int i = 0; i < n; i += 8)
            {
                var v = Math.Abs(buffer[i]);
                if (v > max) max = v;
            }
            _onPeak(Math.Clamp(max, 0f, 1f));
            return n;
        }
    }

    private sealed class NVorbisLoopSampleProvider : ISampleProvider
    {
        private readonly VorbisReader _reader;
        private readonly Func<double> _loopLenProvider;
        private readonly object _seekLock = new();
        private float[] _scratch = new float[4096];

        public NVorbisLoopSampleProvider(VorbisReader reader, Func<double> loopLenProvider)
        {
            _reader = reader;
            _loopLenProvider = loopLenProvider;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(reader.SampleRate, reader.Channels);
        }

        public WaveFormat WaveFormat { get; }

        public void SeekSeconds(double seconds)
        {
            lock (_seekLock)
            {
                try
                {
                    var totalSec = Math.Max(1.0, _reader.TotalTime.TotalSeconds);
                    var clamped = seconds % totalSec;
                    _reader.TimePosition = TimeSpan.FromSeconds(clamped);
                }
                catch { }
            }
        }

        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            lock (_seekLock)
            {
                if (_scratch.Length < buffer.Length)
                    _scratch = new float[buffer.Length];
                int totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    int want = buffer.Length - totalRead;
                    int read = _reader.ReadSamples(_scratch, 0, want);
                    if (read == 0)
                    {
                        _reader.SamplePosition = 0;
                        read = _reader.ReadSamples(_scratch, 0, want);
                        if (read == 0)
                        {
                            buffer[totalRead..].Clear();
                            return buffer.Length;
                        }
                    }
                    _scratch.AsSpan(0, read).CopyTo(buffer.Slice(totalRead, read));
                    totalRead += read;

                    var loopSec = _loopLenProvider();
                    if (_reader.TimePosition.TotalSeconds >= loopSec)
                        _reader.SamplePosition = 0;
                }
                return totalRead;
            }
        }
    }

    private sealed class TrackPeakMeterProvider : ISampleProvider
    {
        private readonly ISampleProvider _inner;
        public double Peak { get; private set; }
        public TrackPeakMeterProvider(ISampleProvider inner) => _inner = inner;
        public WaveFormat WaveFormat => _inner.WaveFormat;

        public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            int n = _inner.Read(buffer);
            float max = 0;
            for (int i = 0; i < n; i += 16)
            {
                var v = Math.Abs(buffer[i]);
                if (v > max) max = v;
            }
            Peak = Math.Clamp(max, 0f, 1f);
            return n;
        }
    }
}
