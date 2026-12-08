namespace EdwinCraft.Audio;

/// <summary>
/// Builds the short block sounds from noise and a sine, so the game ships no audio files.
/// Output is mono 16-bit PCM at <see cref="SampleRate"/>.
/// </summary>
public static class SoundSynth
{
    public const int SampleRate = 22050;

    /// <summary>
    /// A crunchy noise burst for a broken block. <paramref name="brightness"/> (0..1) is how much high
    /// frequency passes the low-pass filter: soft blocks are dull, stone is sharp.
    /// </summary>
    public static short[] Break(float brightness, int seed)
    {
        const float seconds = 0.18f;
        var samples = new short[(int)(SampleRate * seconds)];
        var random = new Random(seed);
        float alpha = Math.Clamp(0.08f + 0.6f * brightness, 0.01f, 1f), filtered = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / SampleRate;
            // A few grains: the envelope restarts quietly every 30 ms, so it crunches instead of hissing.
            float grain = MathF.Exp(-(t % 0.03f) * 120f) * 0.5f + 0.5f;
            float envelope = MathF.Exp(-t * 22f) * grain * Attack(t);
            filtered += alpha * ((float)random.NextDouble() * 2 - 1 - filtered);
            samples[i] = ToPcm(filtered * envelope * 1.6f);
        }
        return samples;
    }

    /// <summary>A soft, short scuff for a footstep, with the same brightness scale as <see cref="Break"/>.</summary>
    public static short[] Step(float brightness, int seed)
    {
        const float seconds = 0.07f;
        var samples = new short[(int)(SampleRate * seconds)];
        var random = new Random(seed);
        float alpha = Math.Clamp(0.05f + 0.4f * brightness, 0.01f, 1f), filtered = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / SampleRate;
            filtered += alpha * ((float)random.NextDouble() * 2 - 1 - filtered);
            samples[i] = ToPcm(filtered * MathF.Exp(-t * 60f) * Attack(t) * 1.4f);
        }
        return samples;
    }

    /// <summary>A splash for entering water: a soft noise wash with a few rising bubble chirps.</summary>
    public static short[] Splash(int seed)
    {
        const float seconds = 0.45f;
        var samples = new short[(int)(SampleRate * seconds)];
        var random = new Random(seed);
        // Bubbles: start time (s) and base frequency (Hz).
        var bubbles = Enumerable.Range(0, 4)
            .Select(_ => (Start: 0.03f + (float)random.NextDouble() * 0.25f, Frequency: 400f + (float)random.NextDouble() * 500f))
            .ToArray();
        float filtered = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / SampleRate;
            filtered += 0.25f * ((float)random.NextDouble() * 2 - 1 - filtered);
            float value = filtered * MathF.Exp(-t * 9f) * 1.5f;
            foreach (var (start, frequency) in bubbles)
            {
                float b = t - start;
                if (b < 0 || b > 0.06f) continue;
                // A bubble's pitch rises as it shrinks.
                value += MathF.Sin(2 * MathF.PI * frequency * (b + 4f * b * b)) * MathF.Exp(-b * 60f) * 0.35f;
            }
            samples[i] = ToPcm(value * Attack(t));
        }
        return samples;
    }

    /// <summary>
    /// Two seconds of rain to loop: a soft hiss with sparse droplet ticks. The filter runs over the end
    /// once before recording, so the loop seam does not click.
    /// </summary>
    public static short[] RainLoop(int seed)
    {
        const float seconds = 2f;
        int length = (int)(SampleRate * seconds);
        var noise = new float[length];
        var random = new Random(seed);
        for (int i = 0; i < length; i++) noise[i] = (float)random.NextDouble() * 2 - 1;
        // Droplets: short bright ticks at random times, wrapped around the loop.
        var ticks = new float[length];
        for (int d = 0; d < 60; d++)
        {
            int start = random.Next(length);
            float amplitude = 0.2f + (float)random.NextDouble() * 0.4f;
            for (int k = 0; k < 120; k++)
                ticks[(start + k) % length] += ((float)random.NextDouble() * 2 - 1) * amplitude * MathF.Exp(-k / 20f);
        }
        float low = 0, band = 0;
        for (int i = length - 2000; i < length; i++) { low += 0.2f * (noise[i] - low); band += 0.5f * (ticks[i] - band); }
        var samples = new short[length];
        for (int i = 0; i < length; i++)
        {
            low += 0.2f * (noise[i] - low);
            band += 0.5f * (ticks[i] - band);
            samples[i] = ToPcm(low * 0.6f + band * 0.8f);
        }
        return samples;
    }

    /// <summary>
    /// Four seconds of night crickets to loop: groups of three short 4.3 kHz pulses at random times,
    /// two voices at slightly different pitches. Chirps never cross the loop seam.
    /// </summary>
    public static short[] CricketLoop(int seed)
    {
        const float seconds = 4f;
        var buffer = new float[(int)(SampleRate * seconds)];
        var random = new Random(seed);
        const float pulse = 0.012f, gap = 0.022f;
        for (int chirp = 0; chirp < 14; chirp++)
        {
            float start = 0.05f + (float)random.NextDouble() * (seconds - 0.2f);
            float frequency = chirp % 2 == 0 ? 4300f : 3900f;
            float amplitude = 0.25f + (float)random.NextDouble() * 0.25f;
            for (int p = 0; p < 3; p++)
            {
                int first = (int)((start + p * gap) * SampleRate), count = (int)(pulse * SampleRate);
                for (int k = 0; k < count && first + k < buffer.Length; k++)
                {
                    float t = (float)k / SampleRate;
                    // Sine-shaped envelope per pulse, so pulses start and end at zero.
                    buffer[first + k] += MathF.Sin(2 * MathF.PI * frequency * t) * MathF.Sin(MathF.PI * k / count) * amplitude;
                }
            }
        }
        return buffer.Select(ToPcm).ToArray();
    }

    /// <summary>A short low thump for a placed block.</summary>
    public static short[] Place(int seed)
    {
        const float seconds = 0.09f;
        var samples = new short[(int)(SampleRate * seconds)];
        var random = new Random(seed);
        float filtered = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / SampleRate;
            // The pitch drops from 180 Hz to about 90 Hz, which reads as a knock.
            float phase = 2 * MathF.PI * (90f * t + 90f * (1 - MathF.Exp(-t * 40f)) / 40f);
            filtered += 0.3f * ((float)random.NextDouble() * 2 - 1 - filtered);
            float envelope = MathF.Exp(-t * 45f) * Attack(t);
            samples[i] = ToPcm((MathF.Sin(phase) * 0.8f + filtered * 0.5f) * envelope);
        }
        return samples;
    }

    /// <summary>How bright a block sounds when broken, by its registry name.</summary>
    public static float BrightnessFor(string? blockName) => blockName switch
    {
        "core:stone" => 0.9f,
        "core:wood_planks" or "core:tree_log" => 0.5f,
        "core:snow" or "core:tree_leaves" => 0.15f,
        _ => 0.3f // dirt, grass and anything new
    };

    // 2 ms fade-in avoids a click at the start.
    private static float Attack(float t) => Math.Min(1f, t / 0.002f);

    private static short ToPcm(float value) => (short)(Math.Clamp(value, -1f, 1f) * short.MaxValue);
}
