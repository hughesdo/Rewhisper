namespace Rewhisper.Core.Audio;

/// <summary>
/// Minimal in-place iterative radix-2 Cooley-Tukey FFT. Used to turn mic samples into a
/// magnitude spectrum for the overlay's iChannel0 audio texture (§6). Pure and allocation-
/// light so it can run per animation frame.
/// </summary>
public static class Fft
{
    /// <summary>
    /// Forward transform, in place. <paramref name="re"/> and <paramref name="im"/> must be
    /// the same length and a power of two.
    /// </summary>
    public static void Forward(double[] re, double[] im)
    {
        int n = re.Length;
        if (n == 0 || (n & (n - 1)) != 0)
            throw new ArgumentException("FFT length must be a power of two.", nameof(re));
        if (im.Length != n)
            throw new ArgumentException("Real and imaginary arrays must be the same length.", nameof(im));

        // Bit-reversal permutation.
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }

        // Danielson-Lanczos butterflies.
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            double wRe = Math.Cos(ang), wIm = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double curRe = 1.0, curIm = 0.0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = i + k + len / 2;
                    double bRe = re[b] * curRe - im[b] * curIm;
                    double bIm = re[b] * curIm + im[b] * curRe;
                    re[b] = re[a] - bRe; im[b] = im[a] - bIm;
                    re[a] += bRe; im[a] += bIm;
                    double nextRe = curRe * wRe - curIm * wIm;
                    curIm = curRe * wIm + curIm * wRe;
                    curRe = nextRe;
                }
            }
        }
    }
}
