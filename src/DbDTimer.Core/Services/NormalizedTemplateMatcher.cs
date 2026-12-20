using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>
/// Лёгкий matcher на чистом C# (без OpenCV и нативных DLL).
/// Сравнивает кадр и шаблон на сетке 40×40 с помощью нормализованной кросс-корреляции (NCC)
/// по яркости и каналу «красности» (кровь). Учитывает alpha-маску шаблона, но игнорирует
/// альфа-байт входного кадра (Win32 BitBlt может оставлять alpha = 0).
/// </summary>
public sealed class NormalizedTemplateMatcher : ITemplateMatcher
{
    private const int SampleSize = 40;
    private const int SamplePixels = SampleSize * SampleSize;
    private const int MinValidPixels = 16;
    private const byte AlphaThreshold = 128;
    private const double MinRedStdDev = 8.0;

    public HudDetectionResult Match(HudFrame frame, IReadOnlyList<HudTemplate> templates)
    {
        var now = DateTime.UtcNow;
        if (frame.Width <= 0 || frame.Height <= 0 || frame.BgraPixels.Length == 0 || templates.Count == 0)
        {
            return new HudDetectionResult(SurvivorHudState.Unknown, 0, now);
        }

        var frameLum = new double[SamplePixels];
        var frameRed = new double[SamplePixels];
        SampleFrame(frame, frameLum, frameRed);

        var tplLum = new double[SamplePixels];
        var tplRed = new double[SamplePixels];
        var tplValid = new bool[SamplePixels];

        var bestState = SurvivorHudState.Unknown;
        double bestScore = 0;

        foreach (var template in templates)
        {
            if (template.Frame.Width <= 0 || template.Frame.Height <= 0 || template.Frame.BgraPixels.Length == 0)
            {
                continue;
            }

            double score = ComputeSimilarity(frameLum, frameRed, template.Frame, tplLum, tplRed, tplValid);
            if (score > bestScore)
            {
                bestScore = score;
                bestState = template.State;
            }
        }

        return new HudDetectionResult(bestState, Math.Clamp(bestScore, 0.0, 1.0), now);
    }

    /// <summary>Возвращает оценки сходства по всем шаблонам (по убыванию) для диагностики в отладке.</summary>
    public IReadOnlyList<(string Name, SurvivorHudState State, double Score)> ScoreAll(
        HudFrame frame,
        IReadOnlyList<HudTemplate> templates)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || frame.BgraPixels.Length == 0 || templates.Count == 0)
        {
            return Array.Empty<(string, SurvivorHudState, double)>();
        }

        var frameLum = new double[SamplePixels];
        var frameRed = new double[SamplePixels];
        SampleFrame(frame, frameLum, frameRed);

        var tplLum = new double[SamplePixels];
        var tplRed = new double[SamplePixels];
        var tplValid = new bool[SamplePixels];

        var scores = new List<(string Name, SurvivorHudState State, double Score)>(templates.Count);
        foreach (var template in templates)
        {
            if (template.Frame.Width <= 0 || template.Frame.Height <= 0 || template.Frame.BgraPixels.Length == 0)
            {
                continue;
            }

            double score = ComputeSimilarity(frameLum, frameRed, template.Frame, tplLum, tplRed, tplValid);
            scores.Add((template.Name, template.State, Math.Clamp(score, 0.0, 1.0)));
        }

        return scores.OrderByDescending(s => s.Score).ToList();
    }

    private static void SampleFrame(HudFrame frame, double[] lum, double[] red)
    {
        var pixels = frame.BgraPixels;
        for (int y = 0; y < SampleSize; y++)
        {
            int srcY = y * frame.Height / SampleSize;
            int rowOffset = srcY * frame.Stride;

            for (int x = 0; x < SampleSize; x++)
            {
                int srcX = x * frame.Width / SampleSize;
                int offset = rowOffset + (srcX * 4);
                int idx = (y * SampleSize) + x;

                double b = pixels[offset];
                double g = pixels[offset + 1];
                double r = pixels[offset + 2];

                lum[idx] = (0.114 * b) + (0.587 * g) + (0.299 * r);
                red[idx] = r - (0.5 * (g + b));
            }
        }
    }

    private static double ComputeSimilarity(
        double[] frameLum,
        double[] frameRed,
        HudFrame template,
        double[] tplLum,
        double[] tplRed,
        bool[] tplValid)
    {
        var pixels = template.BgraPixels;
        int validCount = 0;

        for (int y = 0; y < SampleSize; y++)
        {
            int srcY = y * template.Height / SampleSize;
            int rowOffset = srcY * template.Stride;

            for (int x = 0; x < SampleSize; x++)
            {
                int srcX = x * template.Width / SampleSize;
                int offset = rowOffset + (srcX * 4);
                int idx = (y * SampleSize) + x;

                bool isVisible = pixels[offset + 3] >= AlphaThreshold;
                tplValid[idx] = isVisible;
                if (!isVisible)
                {
                    continue;
                }

                double b = pixels[offset];
                double g = pixels[offset + 1];
                double r = pixels[offset + 2];

                tplLum[idx] = (0.114 * b) + (0.587 * g) + (0.299 * r);
                tplRed[idx] = r - (0.5 * (g + b));
                validCount++;
            }
        }

        if (validCount < MinValidPixels)
        {
            return 0;
        }

        double lumNcc = ComputeMaskedNcc(frameLum, tplLum, tplValid, validCount, out _, out _);
        double redNcc = ComputeMaskedNcc(frameRed, tplRed, tplValid, validCount, out double frameRedEnergy, out double tplRedStd);

        // Для шаблонов с кровью (Injured, Dying, Hooked) учитываем и форму, и распределение красного.
        if (tplRedStd >= MinRedStdDev)
        {
            return (0.55 * Math.Max(0, lumNcc)) + (0.45 * Math.Max(0, redNcc));
        }

        // Для монохромных шаблонов (Healthy) штрафуем кадры с явной кровью.
        double tplRedEnergy = ComputeMaskedAbsMean(tplRed, tplValid, validCount);
        double redDiff = Math.Abs(frameRedEnergy - tplRedEnergy);
        double penalty = Math.Clamp(redDiff / 60.0, 0.0, 1.0);
        return Math.Max(0, lumNcc) * (1.0 - penalty);
    }

    private static double ComputeMaskedNcc(
        double[] a,
        double[] b,
        bool[] valid,
        int validCount,
        out double meanAbsA,
        out double stdDevB)
    {
        double sumA = 0;
        double sumB = 0;
        double sumAbsA = 0;

        for (int i = 0; i < SamplePixels; i++)
        {
            if (!valid[i])
            {
                continue;
            }

            sumA += a[i];
            sumB += b[i];
            sumAbsA += Math.Abs(a[i]);
        }

        double meanA = sumA / validCount;
        double meanB = sumB / validCount;
        meanAbsA = sumAbsA / validCount;

        double cov = 0;
        double varA = 0;
        double varB = 0;

        for (int i = 0; i < SamplePixels; i++)
        {
            if (!valid[i])
            {
                continue;
            }

            double da = a[i] - meanA;
            double db = b[i] - meanB;
            cov += da * db;
            varA += da * da;
            varB += db * db;
        }

        stdDevB = Math.Sqrt(varB / validCount);
        double denom = Math.Sqrt(varA * varB);
        return denom < 1e-6 ? 0 : cov / denom;
    }

    private static double ComputeMaskedAbsMean(double[] values, bool[] valid, int validCount)
    {
        double sum = 0;
        for (int i = 0; i < SamplePixels; i++)
        {
            if (valid[i])
            {
                sum += Math.Abs(values[i]);
            }
        }

        return sum / validCount;
    }
}
