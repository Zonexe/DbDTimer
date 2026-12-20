using System.Runtime.CompilerServices;
using DbDTimer.Core.Models;

namespace DbDTimer.Core.Services;

/// <summary>
/// Устойчивый matcher на чистом C# (без OpenCV и нативных DLL).
/// Поддерживает одновременно:
/// 1) авто-маску (alpha-маска для прозрачных PNG, эллиптическая + salience-маска для кадров из игры);
/// 2) поиск со сдвигом и небольшим масштабом (грубый проход + точное уточнение);
/// 3) многоканальное сравнение: контуры (Sobel), чистый багровый цвет (кровь с подавлением оранжевого) и яркость.
/// </summary>
public sealed class NormalizedTemplateMatcher : ITemplateMatcher
{
    private const int SampleSize = 40;
    private const int SamplePixels = SampleSize * SampleSize;
    private const double MinValidWeight = 16.0;
    private const double MinCoverageRatio = 0.55;
    private const byte AlphaThreshold = 128;
    private const double MinCrimsonStdDev = 8.0;

    private static readonly double[] CoarseScales = { 0.88, 1.0, 1.12 };
    private static readonly int[] CoarseShifts = { -6, -3, 0, 3, 6 };

    private static readonly ConditionalWeakTable<HudTemplate, PreparedTemplate> TemplateCache = new();

    private sealed class FeatureGrid
    {
        public required double[] Lum { get; init; }

        public required double[] Crimson { get; init; }

        public required double[] Edge { get; init; }
    }

    private sealed class PreparedTemplate
    {
        public required FeatureGrid Features { get; init; }

        public required double[] Weights { get; init; }

        public required double TotalWeight { get; init; }

        public required bool HasCrimson { get; init; }

        public required bool IsAlphaMasked { get; init; }

        public required double CrimsonEnergy { get; init; }
    }

    public HudDetectionResult Match(HudFrame frame, IReadOnlyList<HudTemplate> templates)
    {
        var now = DateTime.UtcNow;
        if (!IsValidFrame(frame) || templates.Count == 0)
        {
            return new HudDetectionResult(SurvivorHudState.Unknown, 0, now);
        }

        var frameGrid = ExtractFeatures(frame);
        var bestState = SurvivorHudState.Unknown;
        double bestScore = 0;

        foreach (var template in templates)
        {
            if (!IsValidFrame(template.Frame))
            {
                continue;
            }

            var prepared = GetOrPrepareTemplate(template);
            double score = FindBestAlignmentScore(frameGrid, prepared);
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
        if (!IsValidFrame(frame) || templates.Count == 0)
        {
            return Array.Empty<(string, SurvivorHudState, double)>();
        }

        var frameGrid = ExtractFeatures(frame);
        var scores = new List<(string Name, SurvivorHudState State, double Score)>(templates.Count);

        foreach (var template in templates)
        {
            if (!IsValidFrame(template.Frame))
            {
                continue;
            }

            var prepared = GetOrPrepareTemplate(template);
            double score = FindBestAlignmentScore(frameGrid, prepared);
            scores.Add((template.Name, template.State, Math.Clamp(score, 0.0, 1.0)));
        }

        return scores.OrderByDescending(s => s.Score).ToList();
    }

    private static bool IsValidFrame(HudFrame frame) =>
        frame.Width > 0 &&
        frame.Height > 0 &&
        frame.Stride >= frame.Width * 4 &&
        frame.BgraPixels.Length >= ((frame.Height - 1) * frame.Stride) + (frame.Width * 4);

    private static PreparedTemplate GetOrPrepareTemplate(HudTemplate template) =>
        TemplateCache.GetValue(template, static t => PrepareTemplate(t.Frame));

    private static PreparedTemplate PrepareTemplate(HudFrame frame)
    {
        var features = ExtractFeatures(frame);
        var alphaVisible = new bool[SamplePixels];
        int transparentCount = 0;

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

                bool visible = pixels[offset + 3] >= AlphaThreshold;
                alphaVisible[idx] = visible;
                if (!visible)
                {
                    transparentCount++;
                }
            }
        }

        bool isAlphaMasked = transparentCount >= SamplePixels / 10;
        double[] weights;

        if (isAlphaMasked)
        {
            // Для прозрачных PNG не используем мусорный RGB под alpha = 0:
            // контур берём из самой alpha-маски, а кровь на прозрачных пикселях обнуляем.
            var alphaSignal = new double[SamplePixels];
            for (int i = 0; i < SamplePixels; i++)
            {
                if (alphaVisible[i])
                {
                    alphaSignal[i] = 255.0;
                }
                else
                {
                    features.Crimson[i] = 0.0;
                }
            }

            features = new FeatureGrid
            {
                Lum = features.Lum,
                Crimson = features.Crimson,
                Edge = ComputeSobel(alphaSignal),
            };
            weights = BuildAlphaWeights(alphaVisible);
        }
        else
        {
            weights = BuildAutoMask(features);
        }

        double totalWeight = 0;
        double sumCrimson = 0;
        double sumAbsCrimson = 0;

        for (int i = 0; i < SamplePixels; i++)
        {
            double w = weights[i];
            if (w <= 0)
            {
                continue;
            }

            totalWeight += w;
            sumCrimson += w * features.Crimson[i];
            sumAbsCrimson += w * Math.Abs(features.Crimson[i]);
        }

        double meanCrimson = totalWeight > 0 ? sumCrimson / totalWeight : 0;
        double varCrimson = 0;
        for (int i = 0; i < SamplePixels; i++)
        {
            double w = weights[i];
            if (w <= 0)
            {
                continue;
            }

            double d = features.Crimson[i] - meanCrimson;
            varCrimson += w * d * d;
        }

        double crimsonStd = totalWeight > 0 ? Math.Sqrt(varCrimson / totalWeight) : 0;

        return new PreparedTemplate
        {
            Features = features,
            Weights = weights,
            TotalWeight = totalWeight,
            HasCrimson = crimsonStd >= MinCrimsonStdDev,
            IsAlphaMasked = isAlphaMasked,
            CrimsonEnergy = totalWeight > 0 ? sumAbsCrimson / totalWeight : 0,
        };
    }

    /// <summary>Для прозрачных PNG: полный вес на пикселях иконки и мягкий фон внутри эллипса для контраста.</summary>
    private static double[] BuildAlphaWeights(bool[] alphaVisible)
    {
        const double center = (SampleSize - 1) / 2.0;
        var weights = new double[SamplePixels];

        for (int y = 0; y < SampleSize; y++)
        {
            double ny = (y - center) / center;
            for (int x = 0; x < SampleSize; x++)
            {
                double nx = (x - center) / center;
                double dist = Math.Sqrt((nx * nx) + (ny * ny));
                double spatial = dist <= 0.72
                    ? 1.0
                    : dist >= 0.96
                        ? 0.0
                        : 1.0 - ((dist - 0.72) / 0.24);

                int idx = (y * SampleSize) + x;
                weights[idx] = alphaVisible[idx] ? 1.0 : spatial * 0.35;
            }
        }

        return weights;
    }

    /// <summary>
    /// Для непрозрачных кадров из игры: отсекаем углы с фоном карты мягким эллипсом
    /// и усиливаем вес пикселей с чётким контуром или чистым багровым цветом иконки.
    /// </summary>
    private static double[] BuildAutoMask(FeatureGrid features)
    {
        const double center = (SampleSize - 1) / 2.0;

        double maxEdge = 1e-6;
        double maxCrimson = 1e-6;

        for (int y = 0; y < SampleSize; y++)
        {
            double ny = (y - center) / center;
            for (int x = 0; x < SampleSize; x++)
            {
                double nx = (x - center) / center;
                if ((nx * nx) + (ny * ny) > 0.85)
                {
                    continue;
                }

                int idx = (y * SampleSize) + x;
                if (features.Edge[idx] > maxEdge)
                {
                    maxEdge = features.Edge[idx];
                }

                if (features.Crimson[idx] > maxCrimson)
                {
                    maxCrimson = features.Crimson[idx];
                }
            }
        }

        var weights = new double[SamplePixels];
        for (int y = 0; y < SampleSize; y++)
        {
            double ny = (y - center) / center;
            for (int x = 0; x < SampleSize; x++)
            {
                double nx = (x - center) / center;
                double dist = Math.Sqrt((nx * nx) + (ny * ny));

                // В центре (d <= 0.72) вес полный; к углам (d -> 0.96) плавно падает в ноль.
                double spatial = dist <= 0.72
                    ? 1.0
                    : dist >= 0.96
                        ? 0.0
                        : 1.0 - ((dist - 0.72) / 0.24);

                int idx = (y * SampleSize) + x;
                double normEdge = features.Edge[idx] / maxEdge;
                double normCrimson = features.Crimson[idx] / maxCrimson;
                double salience = 0.20 + (0.80 * Math.Clamp(Math.Max(normEdge, normCrimson), 0.0, 1.0));

                weights[idx] = spatial * salience;
            }
        }

        return weights;
    }

    private static FeatureGrid ExtractFeatures(HudFrame frame)
    {
        var lum = new double[SamplePixels];
        var crimson = new double[SamplePixels];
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

                // Чистый багровый: сильный R над G и B, минус оранжево-жёлтая составляющая (G - B).
                crimson[idx] = Math.Max(0.0, (r - Math.Max(g, b)) - Math.Max(0.0, g - b));
            }
        }

        var lumEdge = ComputeSobel(lum);
        var crimsonEdge = ComputeSobel(crimson);
        var edge = new double[SamplePixels];
        for (int i = 0; i < SamplePixels; i++)
        {
            // Контур виден даже тогда, когда красная иконка и зелёный/серый фон совпадают по яркости.
            edge[i] = Math.Max(lumEdge[i], crimsonEdge[i]);
        }

        return new FeatureGrid
        {
            Lum = lum,
            Crimson = crimson,
            Edge = edge,
        };
    }

    private static double[] ComputeSobel(double[] channel)
    {
        var edge = new double[SamplePixels];
        for (int y = 0; y < SampleSize; y++)
        {
            int y0 = Math.Max(0, y - 1);
            int y1 = Math.Min(SampleSize - 1, y + 1);

            for (int x = 0; x < SampleSize; x++)
            {
                int x0 = Math.Max(0, x - 1);
                int x1 = Math.Min(SampleSize - 1, x + 1);

                double gx =
                    (-channel[(y0 * SampleSize) + x0] + channel[(y0 * SampleSize) + x1]) +
                    (-2.0 * channel[(y * SampleSize) + x0] + 2.0 * channel[(y * SampleSize) + x1]) +
                    (-channel[(y1 * SampleSize) + x0] + channel[(y1 * SampleSize) + x1]);

                double gy =
                    (-channel[(y0 * SampleSize) + x0] - 2.0 * channel[(y0 * SampleSize) + x] - channel[(y0 * SampleSize) + x1]) +
                    (channel[(y1 * SampleSize) + x0] + 2.0 * channel[(y1 * SampleSize) + x] + channel[(y1 * SampleSize) + x1]);

                edge[(y * SampleSize) + x] = Math.Abs(gx) + Math.Abs(gy);
            }
        }

        return edge;
    }

    private static double FindBestAlignmentScore(FeatureGrid frame, PreparedTemplate template)
    {
        if (template.TotalWeight < MinValidWeight)
        {
            return 0;
        }

        double bestCoarse = 0;
        double bestScale = 1.0;
        int bestDx = 0;
        int bestDy = 0;

        // Грубый поиск по масштабу и сдвигу (шаг 2 px — очень быстро).
        foreach (double scale in CoarseScales)
        {
            foreach (int dy in CoarseShifts)
            {
                foreach (int dx in CoarseShifts)
                {
                    double score = EvaluateAlignment(frame, template, scale, dx, dy, step: 2);
                    if (score > bestCoarse)
                    {
                        bestCoarse = score;
                        bestScale = scale;
                        bestDx = dx;
                        bestDy = dy;
                    }
                }
            }
        }

        // Локальное уточнение вокруг лучшего кандидата на полной сетке (шаг 1 px).
        double bestFine = EvaluateAlignment(frame, template, bestScale, bestDx, bestDy, step: 1);
        for (int ds = -1; ds <= 1; ds++)
        {
            double scale = Math.Clamp(bestScale + (ds * 0.05), 0.75, 1.25);
            for (int dy = bestDy - 1; dy <= bestDy + 1; dy++)
            {
                for (int dx = bestDx - 1; dx <= bestDx + 1; dx++)
                {
                    if (ds == 0 && dx == bestDx && dy == bestDy)
                    {
                        continue;
                    }

                    double score = EvaluateAlignment(frame, template, scale, dx, dy, step: 1);
                    if (score > bestFine)
                    {
                        bestFine = score;
                    }
                }
            }
        }

        return bestFine;
    }

    private static double EvaluateAlignment(
        FeatureGrid frame,
        PreparedTemplate template,
        double scale,
        int dx,
        int dy,
        int step)
    {
        const double center = (SampleSize - 1) / 2.0;

        double sumW = 0;
        double sumFLum = 0;
        double sumTLum = 0;
        double sumFEdge = 0;
        double sumTEdge = 0;
        double sumFCrim = 0;
        double sumTCrim = 0;
        double sumAbsFCrim = 0;

        var weights = template.Weights;
        var tpl = template.Features;

        for (int ty = 0; ty < SampleSize; ty += step)
        {
            int fy = (int)Math.Round(((ty - center) * scale) + center + dy);
            if (fy is < 0 or >= SampleSize)
            {
                continue;
            }

            int tRow = ty * SampleSize;
            int fRow = fy * SampleSize;

            for (int tx = 0; tx < SampleSize; tx += step)
            {
                double w = weights[tRow + tx];
                if (w <= 0)
                {
                    continue;
                }

                int fx = (int)Math.Round(((tx - center) * scale) + center + dx);
                if (fx is < 0 or >= SampleSize)
                {
                    continue;
                }

                int tIdx = tRow + tx;
                int fIdx = fRow + fx;

                sumW += w;
                sumFLum += w * frame.Lum[fIdx];
                sumTLum += w * tpl.Lum[tIdx];
                sumFEdge += w * frame.Edge[fIdx];
                sumTEdge += w * tpl.Edge[tIdx];
                sumFCrim += w * frame.Crimson[fIdx];
                sumTCrim += w * tpl.Crimson[tIdx];
                sumAbsFCrim += w * Math.Abs(frame.Crimson[fIdx]);
            }
        }

        double expectedWeight = step == 1 ? template.TotalWeight : template.TotalWeight / (step * step);
        if (sumW < MinValidWeight / (step * step) || sumW < expectedWeight * MinCoverageRatio)
        {
            return 0;
        }

        double meanFLum = sumFLum / sumW;
        double meanTLum = sumTLum / sumW;
        double meanFEdge = sumFEdge / sumW;
        double meanTEdge = sumTEdge / sumW;
        double meanFCrim = sumFCrim / sumW;
        double meanTCrim = sumTCrim / sumW;

        double covLum = 0, varFLum = 0, varTLum = 0;
        double covEdge = 0, varFEdge = 0, varTEdge = 0;
        double covCrim = 0, varFCrim = 0, varTCrim = 0;

        for (int ty = 0; ty < SampleSize; ty += step)
        {
            int fy = (int)Math.Round(((ty - center) * scale) + center + dy);
            if (fy is < 0 or >= SampleSize)
            {
                continue;
            }

            int tRow = ty * SampleSize;
            int fRow = fy * SampleSize;

            for (int tx = 0; tx < SampleSize; tx += step)
            {
                double w = weights[tRow + tx];
                if (w <= 0)
                {
                    continue;
                }

                int fx = (int)Math.Round(((tx - center) * scale) + center + dx);
                if (fx is < 0 or >= SampleSize)
                {
                    continue;
                }

                int tIdx = tRow + tx;
                int fIdx = fRow + fx;

                double dFL = frame.Lum[fIdx] - meanFLum;
                double dTL = tpl.Lum[tIdx] - meanTLum;
                covLum += w * dFL * dTL;
                varFLum += w * dFL * dFL;
                varTLum += w * dTL * dTL;

                double dFE = frame.Edge[fIdx] - meanFEdge;
                double dTE = tpl.Edge[tIdx] - meanTEdge;
                covEdge += w * dFE * dTE;
                varFEdge += w * dFE * dFE;
                varTEdge += w * dTE * dTE;

                double dFC = frame.Crimson[fIdx] - meanFCrim;
                double dTC = tpl.Crimson[tIdx] - meanTCrim;
                covCrim += w * dFC * dTC;
                varFCrim += w * dFC * dFC;
                varTCrim += w * dTC * dTC;
            }
        }

        double lumNcc = SafeNcc(covLum, varFLum, varTLum);
        double edgeNcc = SafeNcc(covEdge, varFEdge, varTEdge);
        double crimNcc = SafeNcc(covCrim, varFCrim, varTCrim);

        if (template.HasCrimson)
        {
            if (template.IsAlphaMasked)
            {
                return (0.45 * Math.Max(0, edgeNcc)) +
                       (0.55 * Math.Max(0, crimNcc));
            }

            // Для непрозрачных кадров с кровью/красным (Injured, Dying, Hooked): контуры + чистый багровый + яркость.
            return (0.40 * Math.Max(0, edgeNcc)) +
                   (0.45 * Math.Max(0, crimNcc)) +
                   (0.15 * Math.Max(0, lumNcc));
        }

        // Для монохромного шаблона (Healthy): штрафуем кадры, где в центре появилась кровь.
        double frameCrimsonEnergy = sumAbsFCrim / sumW;
        double redDiff = Math.Abs(frameCrimsonEnergy - template.CrimsonEnergy);
        double penalty = Math.Clamp(redDiff / 35.0, 0.0, 1.0);

        if (template.IsAlphaMasked)
        {
            return Math.Max(0, edgeNcc) * (1.0 - penalty);
        }

        return ((0.55 * Math.Max(0, edgeNcc)) + (0.45 * Math.Max(0, lumNcc))) * (1.0 - penalty);
    }

    private static double SafeNcc(double cov, double varA, double varB)
    {
        double denom = Math.Sqrt(varA * varB);
        return denom < 1e-6 ? 0 : cov / denom;
    }
}
