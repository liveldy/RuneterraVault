using RuneterraVault.Modules.Tools.Controls;

namespace RuneterraVault.Modules.Tools.Services;

public static class S19NotePatternBuilder
{
    private static readonly string[] PentatonicSyllables = ["羽", "宫", "商", "角", "徵"];
    private static readonly string[] GuofengPassing = ["D#", "F", "F#", "C#", "G#", "B"];

    private static readonly string[] WesternNotes = ["C", "D", "E", "G", "A"];
    private static readonly string[] WesternPassing = ["C#", "D#", "F#", "G#", "Bb"];

    /// <summary>
    /// Generates loop-aligned visual note &amp; percussion blocks calibrated to TFT Set 19 BPM.
    /// Uses Chinese pentatonic syllables (宫/商/角/徵/羽) exclusively for "Guofeng" (国风),
    /// and standard note pitch labels (C/D/E/G/A...) for Western/Electronic/Rock traits.
    /// </summary>
    public static IReadOnlyList<RollNoteEvent> BuildPattern(string trackId, string bandKey, string pitchMode, int loopBars = 32)
    {
        int totalBeats = Math.Max(16, loopBars * 4);
        var list = new List<RollNoteEvent>();
        int seed = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(trackId));
        var rng = new Random(seed == 0 ? 1901 : seed);

        bool isGuofeng = string.Equals(bandKey, "Guofeng", StringComparison.OrdinalIgnoreCase);
        var scaleLabels = isGuofeng ? PentatonicSyllables : WesternNotes;
        var passingLabels = isGuofeng ? GuofengPassing : WesternPassing;

        if (string.Equals(pitchMode, "percussion", StringComparison.OrdinalIgnoreCase))
        {
            for (int beat = 0; beat < totalBeats; beat++)
            {
                bool barStart = beat % 4 == 0;
                bool beat3 = beat % 4 == 2;
                list.Add(new RollNoteEvent(beat + 0.0, 0.4, 0, "◇", false, true));
                if (rng.NextDouble() > 0.25)
                    list.Add(new RollNoteEvent(beat + 0.5, 0.4, 0, "◇", false, true));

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
                string label = isPassing ? passingLabels[rng.Next(passingLabels.Length)] : scaleLabels[deg];
                list.Add(new RollNoteEvent(cur, dur, deg, label, isPassing, false));
                cur += sustain ? 4.0 : 2.0;
            }
            return list;
        }

        bool isChord = trackId.Contains("chord", StringComparison.OrdinalIgnoreCase);
        double step = isChord ? 1.0 : 1.5;
        double b = 0;
        while (b < totalBeats - 0.5)
        {
            if (rng.NextDouble() < (isChord ? 0.88 : 0.78))
            {
                int deg = rng.Next(0, 5);
                bool passing = rng.NextDouble() < 0.14;
                string lbl = passing ? passingLabels[rng.Next(passingLabels.Length)] : scaleLabels[deg];
                double dur = rng.NextDouble() < 0.35 ? 2.5 : 1.0;
                list.Add(new RollNoteEvent(b, dur, deg, lbl, passing, false));
                if (isChord && rng.NextDouble() < 0.55)
                {
                    int harmDeg = (deg + 2) % 5;
                    list.Add(new RollNoteEvent(b + 0.5, 1.5, harmDeg, scaleLabels[harmDeg], false, false));
                }
            }
            b += step;
        }
        return list;
    }
}
