using System;

namespace PearUI.MenuBar;

/// <summary>From sound samples to the heights of the bars. No Windows calls, so the tests can compile it.</summary>
public static class SoundMath
{
    private const double Lowest = 45, Highest = 14000;   // Hz: outside of it music has little to show
    private const double Floor = -62, Top = -14;         // dB: nothing, and a full bar

    /// <summary>How strong the sound is in <paramref name="bars"/> bands from low to high, each 0 to 1. The number of samples has to be a power of two.</summary>
    public static void Bands(ReadOnlySpan<float> samples, int rate, Span<float> bars)
    {
        int n = samples.Length;
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("The number of samples has to be a power of two.");
        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < n; i++) re[i] = samples[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)));   // fades in and out, or the cut ends would sound in every band
        Transform(re, im);

        double hz = (double)rate / n, top = Math.Min(Highest, rate / 2.0);
        for (int b = 0; b < bars.Length; b++)
        {
            double from = Lowest * Math.Pow(top / Lowest, (double)b / bars.Length), to = Lowest * Math.Pow(top / Lowest, (b + 1.0) / bars.Length);
            int first = Math.Clamp((int)(from / hz), 1, n / 2 - 1), last = Math.Clamp((int)(to / hz), first, n / 2 - 1);
            double most = 0;
            for (int k = first; k <= last; k++) most = Math.Max(most, re[k] * re[k] + im[k] * im[k]);
            double db = 20 * Math.Log10(Math.Sqrt(most) * 4 / n + 1e-9);
            db += 14.0 * b / bars.Length;   // high notes are quieter in nearly all music
            bars[b] = (float)Math.Clamp((db - Floor) / (Top - Floor), 0, 1);
        }
    }

    /// <summary>A bar jumps up quickly and sinks back slowly. The time makes it look the same at any refresh rate.</summary>
    public static float Follow(float shown, float now, double seconds)
    {
        double pace = now > shown ? 28 : 7;
        return (float)(shown + (now - shown) * (1 - Math.Exp(-pace * Math.Clamp(seconds, 0, 0.2))));
    }

    /// <summary>The discrete Fourier transform, in place (Cooley and Tukey's radix-2 method).</summary>
    public static void Transform(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            double angle = -2 * Math.PI / size, stepRe = Math.Cos(angle), stepIm = Math.Sin(angle);
            for (int start = 0; start < n; start += size)
            {
                double wRe = 1, wIm = 0;
                for (int k = start, m = start + size / 2; m < start + size; k++, m++)
                {
                    double tRe = re[m] * wRe - im[m] * wIm, tIm = re[m] * wIm + im[m] * wRe;
                    re[m] = re[k] - tRe; im[m] = im[k] - tIm;
                    re[k] += tRe; im[k] += tIm;
                    (wRe, wIm) = (wRe * stepRe - wIm * stepIm, wRe * stepIm + wIm * stepRe);
                }
            }
        }
    }
}
