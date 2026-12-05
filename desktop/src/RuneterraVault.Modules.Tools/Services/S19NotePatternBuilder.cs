using RuneterraVault.Modules.Tools.Controls;

namespace RuneterraVault.Modules.Tools.Services;

public static class S19NotePatternBuilder
{
    private static readonly string[] PentatonicSyllables = ["羽", "宫", "商", "角", "徵"];
    private static readonly string[] PassingPitches = ["D#", "F", "F#", "C#", "G#", "B"];

    /// <summary>
    /// Generates loop-aligned visual note &amp; percussion blocks for a 32-bar phrase
    /// calibrated cleanly to TFT Set 19's BPM &amp; pentatonic / orchestral phrasing.
    /// </summary>
    public static IReadOnlyList<RollNoteEvent> BuildPattern(string trackId, string pitchMode, int loopBars = 32)
    {
        int totalBeats = Math.Max(16, loopBars * 4);
        var list = new List<RollNoteEvent>();
        int seed = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(trackId));
        var rng = new Random(seed == 0 ? 1901 : seed);

        if (string.Equals(pitchMode, "percussion", StringComparison.OrdinalIgnoreCase))
        {
            for (int beat = 0; beat < totalBeats; beat++)
            {
                bool barStart = beat % 4 == 0;
                bool beat3 = beat % 4 == 2;
                // Hi-hat diamond pulse on offbeats & rolling fills
                list.Add(new RollNoteEvent(beat + 0.0, 0.4, 0, "◇", false, true));
                if (rng.NextDouble() > 0.25)
                    list.Add(new RollNoteEvent(beat + 0.5, 0.4, 0, "◇", false, true));

                // Deep taiko / kick dot pulse on structural beats
                if (barStart || (beat3 && rng.NextDouble() > 0.25) || (beat % 8 == 7 && rng.NextDouble() > 0.4))
                    list.Add(new RollNoteEvent(beat + 0.0, 0.5, 1, "●", false, true));
            }
            return list;
        }

        if (string.Equals(pitchMode, "bass", StringComparison.OrdinalIgnoreCase))
        {
            double cur = 0;
            while (cur < totalBeats - 1)
            {
                int deg = rng.Next(0, 5);
                bool sustain = cur % 4 == 0;
                double dur = sustain ? 3.5 : 1.5;
                bool isPassing = !sustain && rng.NextDouble() < 0.28;
                string label = isPassing ? PassingPitches[rng.Next(PassingPitches.Length)] : PentatonicSyllables[deg];
                list.Add(new RollNoteEvent(cur, dur, deg, label, isPassing, false));
                cur += sustain ? 4.0 : 2.0;
            }
            return list;
        }

        // Top melody or Chord arpeggio pattern
        bool isChord = trackId.Contains("chord", StringComparison.OrdinalIgnoreCase);
        double step = isChord ? 1.0 : 1.5;
        double b = 0;
        while (b < totalBeats - 0.5)
        {
            if (rng.NextDouble() < (isChord ? 0.88 : 0.78))
            {
                int deg = rng.Next(0, 5);
                bool passing = rng.NextDouble() < 0.14;
                string lbl = passing ? PassingPitches[rng.Next(PassingPitches.Length)] : PentatonicSyllables[deg];
                double dur = rng.NextDouble() < 0.35 ? 2.5 : 1.0;
                list.Add(new RollNoteEvent(b, dur, deg, lbl, passing, false));
                if (isChord && rng.NextDouble() < 0.55)
                {
                    int harmDeg = (deg + 2) % 5;
                    list.Add(new RollNoteEvent(b + 0.5, 1.5, harmDeg, PentatonicSyllables[harmDeg], false, false));
                }
            }
            b += step;
        }
        return list;
    }
}
