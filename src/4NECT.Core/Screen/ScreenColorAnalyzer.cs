using FourNect.Core.Models;

namespace FourNect.Core.Screen;

public sealed record ScreenAnalysisFrame(
    RgbColor FullColor,
    RgbColor EdgeColor,
    RgbColor VividColor,
    RgbColor BottomActionColor,
    RgbColor LeftColor,
    RgbColor CenterColor,
    RgbColor RightColor,
    RgbColor[] HorizontalPreview16,
    double SceneBrightness,
    bool IsActive,
    RgbColor[]? TopEdge12 = null,
    RgbColor[]? BottomEdge12 = null,
    RgbColor[]? LeftEdge8 = null,
    RgbColor[]? RightEdge8 = null)
{
    public static ScreenAnalysisFrame Empty { get; } = new(
        RgbColor.Black,
        RgbColor.Black,
        RgbColor.Black,
        RgbColor.Black,
        RgbColor.Black,
        RgbColor.Black,
        RgbColor.Black,
        new RgbColor[16],
        0.0,
        false,
        new RgbColor[12],
        new RgbColor[12],
        new RgbColor[8],
        new RgbColor[8]);
}

public static class ScreenColorAnalyzer
{
    public const int PreviewSliceCount = 16;
    public const int HorizontalEdgeSlices = 12;
    public const int VerticalEdgeSlices = 8;
    private const int HueBinCount = 18;
    private const byte BlackBarThreshold = 14;

    public static ScreenAnalysisFrame AnalyzeBgraFrame(
        ReadOnlySpan<byte> bgra,
        int width,
        int height,
        double saturationBoost = 1.35)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
            return ScreenAnalysisFrame.Empty;

        double boost = Math.Clamp(saturationBoost, 0.8, 2.0);

        double fullR = 0, fullG = 0, fullB = 0; int fullCount = 0;
        double edgeR = 0, edgeG = 0, edgeB = 0; int edgeCount = 0;
        double actR = 0, actG = 0, actB = 0; int actCount = 0;
        double leftR = 0, leftG = 0, leftB = 0; int leftCount = 0;
        double midR = 0, midG = 0, midB = 0; int midCount = 0;
        double rightR = 0, rightG = 0, rightB = 0; int rightCount = 0;

        Span<double> sliceR = stackalloc double[PreviewSliceCount];
        Span<double> sliceG = stackalloc double[PreviewSliceCount];
        Span<double> sliceB = stackalloc double[PreviewSliceCount];
        Span<int> sliceCount = stackalloc int[PreviewSliceCount];

        Span<double> topR = stackalloc double[HorizontalEdgeSlices];
        Span<double> topG = stackalloc double[HorizontalEdgeSlices];
        Span<double> topB = stackalloc double[HorizontalEdgeSlices];
        Span<int> topCount = stackalloc int[HorizontalEdgeSlices];

        Span<double> botR = stackalloc double[HorizontalEdgeSlices];
        Span<double> botG = stackalloc double[HorizontalEdgeSlices];
        Span<double> botB = stackalloc double[HorizontalEdgeSlices];
        Span<int> botCount = stackalloc int[HorizontalEdgeSlices];

        Span<double> leftEdgeR = stackalloc double[VerticalEdgeSlices];
        Span<double> leftEdgeG = stackalloc double[VerticalEdgeSlices];
        Span<double> leftEdgeB = stackalloc double[VerticalEdgeSlices];
        Span<int> leftEdgeCount = stackalloc int[VerticalEdgeSlices];

        Span<double> rightEdgeR = stackalloc double[VerticalEdgeSlices];
        Span<double> rightEdgeG = stackalloc double[VerticalEdgeSlices];
        Span<double> rightEdgeB = stackalloc double[VerticalEdgeSlices];
        Span<int> rightEdgeCount = stackalloc int[VerticalEdgeSlices];

        Span<double> hueWeights = stackalloc double[HueBinCount];
        Span<double> hueR = stackalloc double[HueBinCount];
        Span<double> hueG = stackalloc double[HueBinCount];
        Span<double> hueB = stackalloc double[HueBinCount];

        double totalBrightnessSum = 0;
        int totalPixels = width * height;

        int edgeX = Math.Max(1, (int)Math.Round(width * 0.22));
        int edgeY = Math.Max(1, (int)Math.Round(height * 0.22));
        int actX0 = (int)Math.Floor(width * 0.15);
        int actX1 = (int)Math.Ceiling(width * 0.85);
        int actY0 = (int)Math.Floor(height * 0.35);
        int actY1 = (int)Math.Ceiling(height * 0.92);

        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * width * 4;
            bool isTopEdge = y < edgeY;
            bool isBottomEdge = y >= height - edgeY;
            bool isEdgeY = isTopEdge || isBottomEdge;
            bool isActY = y >= actY0 && y < actY1;
            double ny = (double)y / height;
            int vSlice = Math.Clamp((int)(ny * VerticalEdgeSlices), 0, VerticalEdgeSlices - 1);

            for (int x = 0; x < width; x++)
            {
                int idx = rowOffset + x * 4;
                byte b = bgra[idx];
                byte g = bgra[idx + 1];
                byte r = bgra[idx + 2];

                int maxCh = Math.Max(r, Math.Max(g, b));
                totalBrightnessSum += maxCh / 255.0;

                if (maxCh < BlackBarThreshold)
                    continue;

                fullR += r; fullG += g; fullB += b; fullCount++;

                bool isLeftEdge = x < edgeX;
                bool isRightEdge = x >= width - edgeX;
                bool isEdge = isEdgeY || isLeftEdge || isRightEdge;
                if (isEdge)
                {
                    edgeR += r; edgeG += g; edgeB += b; edgeCount++;
                }

                double nx = (double)x / width;
                int hSlice = Math.Clamp((int)(nx * HorizontalEdgeSlices), 0, HorizontalEdgeSlices - 1);

                if (isTopEdge)
                {
                    topR[hSlice] += r; topG[hSlice] += g; topB[hSlice] += b; topCount[hSlice]++;
                }
                if (isBottomEdge)
                {
                    botR[hSlice] += r; botG[hSlice] += g; botB[hSlice] += b; botCount[hSlice]++;
                }
                if (isLeftEdge)
                {
                    // Store bottom-to-top so clockwise Left -> Top -> Right -> Bottom flows continuously
                    int invV = VerticalEdgeSlices - 1 - vSlice;
                    leftEdgeR[invV] += r; leftEdgeG[invV] += g; leftEdgeB[invV] += b; leftEdgeCount[invV]++;
                }
                if (isRightEdge)
                {
                    rightEdgeR[vSlice] += r; rightEdgeG[vSlice] += g; rightEdgeB[vSlice] += b; rightEdgeCount[vSlice]++;
                }

                if (isActY && x >= actX0 && x < actX1)
                {
                    actR += r; actG += g; actB += b; actCount++;
                }

                if (nx < 1.0 / 3.0)
                {
                    leftR += r; leftG += g; leftB += b; leftCount++;
                }
                else if (nx < 2.0 / 3.0)
                {
                    midR += r; midG += g; midB += b; midCount++;
                }
                else
                {
                    rightR += r; rightG += g; rightB += b; rightCount++;
                }

                int sliceIdx = Math.Clamp((int)(nx * PreviewSliceCount), 0, PreviewSliceCount - 1);
                sliceR[sliceIdx] += r;
                sliceG[sliceIdx] += g;
                sliceB[sliceIdx] += b;
                sliceCount[sliceIdx]++;

                var (h, s, v) = new RgbColor(r, g, b).ToHsv();
                if (s > 0.14 && v > 0.14)
                {
                    double weight = s * s * v;
                    int bin = Math.Clamp((int)(h / (360.0 / HueBinCount)), 0, HueBinCount - 1);
                    hueWeights[bin] += weight;
                    hueR[bin] += r * weight;
                    hueG[bin] += g * weight;
                    hueB[bin] += b * weight;
                }
            }
        }

        double sceneBrightness = totalPixels > 0 ? Math.Clamp(totalBrightnessSum / totalPixels, 0.0, 1.0) : 0.0;

        if (fullCount == 0)
            return ScreenAnalysisFrame.Empty with { SceneBrightness = sceneBrightness, IsActive = true };

        RgbColor fullColor = BoostAndBuild(fullR, fullG, fullB, fullCount, boost);
        RgbColor edgeColor = edgeCount > 0 ? BoostAndBuild(edgeR, edgeG, edgeB, edgeCount, boost) : fullColor;
        RgbColor bottomActionColor = actCount > 0 ? BoostAndBuild(actR, actG, actB, actCount, boost) : fullColor;
        RgbColor leftColor = leftCount > 0 ? BoostAndBuild(leftR, leftG, leftB, leftCount, boost) : fullColor;
        RgbColor centerColor = midCount > 0 ? BoostAndBuild(midR, midG, midB, midCount, boost) : fullColor;
        RgbColor rightColor = rightCount > 0 ? BoostAndBuild(rightR, rightG, rightB, rightCount, boost) : fullColor;

        int bestBin = -1;
        double bestWeight = 0;
        double totalHueWeight = 0;
        for (int i = 0; i < HueBinCount; i++)
        {
            totalHueWeight += hueWeights[i];
            if (hueWeights[i] > bestWeight)
            {
                bestWeight = hueWeights[i];
                bestBin = i;
            }
        }

        RgbColor vividColor = (bestBin >= 0 && bestWeight > 0.001 && totalHueWeight > fullCount * 0.01)
            ? BoostWeightedColor(hueR[bestBin] / bestWeight, hueG[bestBin] / bestWeight, hueB[bestBin] / bestWeight, boost)
            : fullColor;

        var preview = new RgbColor[PreviewSliceCount];
        for (int i = 0; i < PreviewSliceCount; i++)
            preview[i] = sliceCount[i] > 0 ? BoostAndBuild(sliceR[i], sliceG[i], sliceB[i], sliceCount[i], boost) : RgbColor.Black;

        var topEdge = new RgbColor[HorizontalEdgeSlices];
        var botEdge = new RgbColor[HorizontalEdgeSlices];
        for (int i = 0; i < HorizontalEdgeSlices; i++)
        {
            topEdge[i] = topCount[i] > 0 ? BoostAndBuild(topR[i], topG[i], topB[i], topCount[i], boost) : edgeColor;
            botEdge[i] = botCount[i] > 0 ? BoostAndBuild(botR[i], botG[i], botB[i], botCount[i], boost) : bottomActionColor;
        }

        var leftEdge = new RgbColor[VerticalEdgeSlices];
        var rightEdge = new RgbColor[VerticalEdgeSlices];
        for (int i = 0; i < VerticalEdgeSlices; i++)
        {
            leftEdge[i] = leftEdgeCount[i] > 0 ? BoostAndBuild(leftEdgeR[i], leftEdgeG[i], leftEdgeB[i], leftEdgeCount[i], boost) : leftColor;
            rightEdge[i] = rightEdgeCount[i] > 0 ? BoostAndBuild(rightEdgeR[i], rightEdgeG[i], rightEdgeB[i], rightEdgeCount[i], boost) : rightColor;
        }

        return new ScreenAnalysisFrame(
            fullColor,
            edgeColor,
            vividColor,
            bottomActionColor,
            leftColor,
            centerColor,
            rightColor,
            preview,
            sceneBrightness,
            true,
            topEdge,
            botEdge,
            leftEdge,
            rightEdge);
    }

    /// <summary>
    /// Samples per-segment RGB colors for Zonal RGBIC Ambilight based on each segment's assigned monitor edge.
    /// </summary>
    public static RgbColor[] SampleZonalRgbicSegments(
        ScreenAnalysisFrame frame,
        IReadOnlyList<AmbilightSide> segmentSides)
    {
        if (!frame.IsActive || segmentSides.Count == 0)
            return Array.Empty<RgbColor>();

        int leftTotal = 0, topTotal = 0, rightTotal = 0, bottomTotal = 0;
        foreach (var s in segmentSides)
        {
            switch (s)
            {
                case AmbilightSide.Left: leftTotal++; break;
                case AmbilightSide.Top: topTotal++; break;
                case AmbilightSide.Right: rightTotal++; break;
                case AmbilightSide.Bottom: bottomTotal++; break;
            }
        }

        int leftIdx = 0, topIdx = 0, rightIdx = 0, bottomIdx = 0;
        var result = new RgbColor[segmentSides.Count];

        for (int i = 0; i < segmentSides.Count; i++)
        {
            switch (segmentSides[i])
            {
                case AmbilightSide.Left:
                    result[i] = SampleEdgeArray(frame.LeftEdge8, frame.LeftColor, leftIdx++, leftTotal, reverse: false);
                    break;
                case AmbilightSide.Top:
                    result[i] = SampleEdgeArray(frame.TopEdge12, frame.EdgeColor, topIdx++, topTotal, reverse: false);
                    break;
                case AmbilightSide.Right:
                    result[i] = SampleEdgeArray(frame.RightEdge8, frame.RightColor, rightIdx++, rightTotal, reverse: false);
                    break;
                case AmbilightSide.Bottom:
                    // Right-to-left along bottom edge completes a smooth clockwise loop around the monitor
                    result[i] = SampleEdgeArray(frame.BottomEdge12, frame.BottomActionColor, bottomIdx++, bottomTotal, reverse: true);
                    break;
                default:
                    result[i] = RgbColor.Black;
                    break;
            }
        }

        return result;
    }

    private static RgbColor SampleEdgeArray(RgbColor[]? edge, RgbColor fallback, int idx, int total, bool reverse)
    {
        if (edge == null || edge.Length == 0 || total <= 0)
            return fallback;

        double t = total == 1 ? 0.5 : (double)idx / (total - 1);
        if (reverse) t = 1.0 - t;
        int src = Math.Clamp((int)Math.Round(t * (edge.Length - 1)), 0, edge.Length - 1);
        return edge[src];
    }

    private static RgbColor BoostAndBuild(double sumR, double sumG, double sumB, int count, double saturationBoost)
        => BoostWeightedColor(sumR / count, sumG / count, sumB / count, saturationBoost);

    private static RgbColor BoostWeightedColor(double r, double g, double b, double saturationBoost)
    {
        var baseColor = new RgbColor(
            (byte)Math.Clamp(Math.Round(r), 0, 255),
            (byte)Math.Clamp(Math.Round(g), 0, 255),
            (byte)Math.Clamp(Math.Round(b), 0, 255));

        var (h, s, v) = baseColor.ToHsv();
        if (s > 0.05)
        {
            s = Math.Clamp(Math.Pow(s, 0.78) * saturationBoost, 0.0, 1.0);
            return RgbColor.FromHsv(h, s, v);
        }

        return baseColor;
    }
}
