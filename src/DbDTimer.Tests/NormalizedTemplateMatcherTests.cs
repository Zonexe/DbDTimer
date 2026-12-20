using DbDTimer.Core.Models;
using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class NormalizedTemplateMatcherTests
{
    private sealed class FakeFrameSource : IFrameSource
    {
        public string Name => "fake";

        public bool IsAvailable { get; set; } = true;

        public string? StatusWarning { get; set; }

        public HudFrame? NextFrame { get; set; }

        public HudFrame? CaptureFrame(HudRegion region) => NextFrame;

        public void Dispose() { }
    }

    private static HudFrame MakeSolidPattern(
        bool horizontalRedBar,
        byte bgBrightness = 30,
        byte fgBrightness = 220,
        byte alpha = 255)
    {
        const int size = 40;
        int stride = size * 4;
        var pixels = new byte[stride * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int i = (y * stride) + (x * 4);
                bool inBar = horizontalRedBar
                    ? y is >= 14 and <= 24 && x is >= 4 and <= 35
                    : x is >= 14 and <= 24 && y is >= 4 and <= 35;

                if (inBar)
                {
                    pixels[i] = 20;
                    pixels[i + 1] = 20;
                    pixels[i + 2] = fgBrightness;
                    pixels[i + 3] = 255;
                }
                else
                {
                    pixels[i] = bgBrightness;
                    pixels[i + 1] = bgBrightness;
                    pixels[i + 2] = bgBrightness;
                    pixels[i + 3] = alpha;
                }
            }
        }

        return new HudFrame(size, size, stride, pixels);
    }

    private static HudFrame MakeMonochromeFrame(byte bgBrightness = 30, byte fgBrightness = 220)
    {
        const int size = 40;
        int stride = size * 4;
        var pixels = new byte[stride * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int i = (y * stride) + (x * 4);
                bool inSilhouette = x is >= 14 and <= 24 && y is >= 8 and <= 32;
                byte val = inSilhouette ? fgBrightness : bgBrightness;
                pixels[i] = val;
                pixels[i + 1] = val;
                pixels[i + 2] = val;
                pixels[i + 3] = 255;
            }
        }

        return new HudFrame(size, size, stride, pixels);
    }

    [Fact]
    public void Match_EmptyTemplates_ReturnsUnknown()
    {
        var matcher = new NormalizedTemplateMatcher();
        var result = matcher.Match(MakeMonochromeFrame(), Array.Empty<HudTemplate>());

        Assert.Equal(SurvivorHudState.Unknown, result.State);
        Assert.Equal(0, result.Confidence);
    }

    [Fact]
    public void Match_DistinguishesDyingFromInjuredAndHealthy()
    {
        var templates = new[]
        {
            new HudTemplate("healthy.png", SurvivorHudState.Healthy, MakeMonochromeFrame()),
            new HudTemplate("injured.png", SurvivorHudState.Injured, MakeSolidPattern(horizontalRedBar: false)),
            new HudTemplate("dying.png", SurvivorHudState.Dying, MakeSolidPattern(horizontalRedBar: true)),
        };

        var matcher = new NormalizedTemplateMatcher();
        var result = matcher.Match(MakeSolidPattern(horizontalRedBar: true), templates);

        Assert.Equal(SurvivorHudState.Dying, result.State);
        Assert.True(result.Confidence > 0.9);
    }

    [Fact]
    public void Match_IsInvariantToBrightnessShift()
    {
        var templates = new[]
        {
            new HudTemplate("dying.png", SurvivorHudState.Dying, MakeSolidPattern(horizontalRedBar: true, bgBrightness: 20, fgBrightness: 200)),
            new HudTemplate("injured.png", SurvivorHudState.Injured, MakeSolidPattern(horizontalRedBar: false, bgBrightness: 20, fgBrightness: 200)),
        };

        var brighterDying = MakeSolidPattern(horizontalRedBar: true, bgBrightness: 60, fgBrightness: 245);
        var result = new NormalizedTemplateMatcher().Match(brighterDying, templates);

        Assert.Equal(SurvivorHudState.Dying, result.State);
        Assert.True(result.Confidence > 0.9);
    }

    [Fact]
    public void HudDownDetector_TriggersOnceAfterConsecutiveDyingFrames()
    {
        var dyingFrame = MakeSolidPattern(horizontalRedBar: true);
        var injuredFrame = MakeSolidPattern(horizontalRedBar: false);
        var templates = new[]
        {
            new HudTemplate("dying.png", SurvivorHudState.Dying, dyingFrame),
            new HudTemplate("injured.png", SurvivorHudState.Injured, injuredFrame),
        };

        using var source = new FakeFrameSource();
        using var detector = new HudDownDetector(
            source,
            new NormalizedTemplateMatcher(),
            new HudDetectionSettings { RequiredConsecutiveFrames = 3, ConfidenceThreshold = 0.75 });
        detector.UpdateConfiguration(new HudRegion(0, 0, 40, 40), templates);

        int downCount = 0;
        string? lastSource = null;
        detector.DownDetected += (_, e) =>
        {
            downCount++;
            lastSource = e.Source;
        };

        source.NextFrame = injuredFrame;
        detector.AnalyzeOnce();
        Assert.Equal(0, downCount);

        source.NextFrame = dyingFrame;
        detector.AnalyzeOnce();
        detector.AnalyzeOnce();
        Assert.Equal(0, downCount);

        detector.AnalyzeOnce();
        Assert.Equal(1, downCount);
        Assert.Equal("hud", lastSource);

        detector.AnalyzeOnce();
        Assert.Equal(1, downCount);
    }

    [Fact]
    public void HudDownDetector_LostFrame_DoesNotTriggerDown()
    {
        var dyingFrame = MakeSolidPattern(horizontalRedBar: true);
        using var source = new FakeFrameSource { NextFrame = null, StatusWarning = "окно потеряно" };
        using var detector = new HudDownDetector(
            source,
            new NormalizedTemplateMatcher(),
            new HudDetectionSettings { RequiredConsecutiveFrames = 2, ConfidenceThreshold = 0.75 });
        detector.UpdateConfiguration(
            new HudRegion(0, 0, 40, 40),
            new[] { new HudTemplate("dying.png", SurvivorHudState.Dying, dyingFrame) });

        int downCount = 0;
        string? warning = null;
        detector.DownDetected += (_, _) => downCount++;
        detector.FrameAnalyzed += (_, _, w) => warning = w;

        detector.AnalyzeOnce();
        detector.AnalyzeOnce();

        Assert.Equal(0, downCount);
        Assert.Equal("окно потеряно", warning);
    }

    private static HudFrame MakeCustomPattern(
        bool horizontalRedBar,
        byte bgR,
        byte bgG,
        byte bgB,
        int shiftX = 0,
        int shiftY = 0,
        byte alpha = 255)
    {
        const int size = 40;
        int stride = size * 4;
        var pixels = new byte[stride * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int i = (y * stride) + (x * 4);
                int lx = x - shiftX;
                int ly = y - shiftY;
                bool inBar = horizontalRedBar
                    ? ly is >= 15 and <= 23 && lx is >= 7 and <= 31
                    : lx is >= 15 and <= 23 && ly is >= 7 and <= 31;

                if (inBar)
                {
                    pixels[i] = 25;
                    pixels[i + 1] = 20;
                    pixels[i + 2] = 225;
                    pixels[i + 3] = 255;
                }
                else
                {
                    pixels[i] = bgB;
                    pixels[i + 1] = bgG;
                    pixels[i + 2] = bgR;
                    pixels[i + 3] = alpha;
                }
            }
        }

        return new HudFrame(size, size, stride, pixels);
    }

    [Fact]
    public void Match_OpaqueTemplate_IgnoresDifferentMapBackgroundAndShift()
    {
        // Шаблоны сняты на оранжевой стене, а новый кадр — на сине-зелёной карте со сдвигом (+3, -2).
        var templates = new[]
        {
            new HudTemplate("dying.png", SurvivorHudState.Dying, MakeCustomPattern(true, bgR: 210, bgG: 105, bgB: 25)),
            new HudTemplate("injured.png", SurvivorHudState.Injured, MakeCustomPattern(false, bgR: 210, bgG: 105, bgB: 25)),
        };

        var shiftedNewMap = MakeCustomPattern(true, bgR: 35, bgG: 90, bgB: 120, shiftX: 3, shiftY: -2);
        var result = new NormalizedTemplateMatcher().Match(shiftedNewMap, templates);

        Assert.Equal(SurvivorHudState.Dying, result.State);
        Assert.True(result.Confidence > 0.7);
    }

    [Fact]
    public void Match_AlphaMaskedTemplate_IgnoresArbitraryBackground()
    {
        var templates = new[]
        {
            new HudTemplate("dying.png", SurvivorHudState.Dying, MakeCustomPattern(true, bgR: 255, bgG: 255, bgB: 255, alpha: 0)),
            new HudTemplate("injured.png", SurvivorHudState.Injured, MakeCustomPattern(false, bgR: 255, bgG: 255, bgB: 255, alpha: 0)),
        };

        var liveGameFrame = MakeCustomPattern(true, bgR: 40, bgG: 110, bgB: 45, shiftX: 2, shiftY: 2);
        var result = new NormalizedTemplateMatcher().Match(liveGameFrame, templates);

        Assert.Equal(SurvivorHudState.Dying, result.State);
        Assert.True(result.Confidence > 0.75);
    }

    [Fact]
    public void Match_OrangeBackground_DoesNotBeatHealthyOnMonochromeFrame()
    {
        var templates = new[]
        {
            new HudTemplate("healthy.png", SurvivorHudState.Healthy, MakeMonochromeFrame(bgBrightness: 35, fgBrightness: 225)),
            new HudTemplate("dying.png", SurvivorHudState.Dying, MakeCustomPattern(true, bgR: 210, bgG: 110, bgB: 25)),
        };

        var liveHealthy = MakeMonochromeFrame(bgBrightness: 60, fgBrightness: 240);
        var result = new NormalizedTemplateMatcher().Match(liveHealthy, templates);

        Assert.Equal(SurvivorHudState.Healthy, result.State);
    }

    [Fact]
    public void Match_BloodOnFrame_PrefersInjuredOverHealthy()
    {
        var templates = new[]
        {
            new HudTemplate("healthy.png", SurvivorHudState.Healthy, MakeMonochromeFrame(bgBrightness: 35, fgBrightness: 225)),
            new HudTemplate("injured.png", SurvivorHudState.Injured, MakeCustomPattern(false, bgR: 40, bgG: 40, bgB: 40)),
        };

        var liveInjured = MakeCustomPattern(false, bgR: 60, bgG: 50, bgB: 55, shiftX: -2, shiftY: 1);
        var result = new NormalizedTemplateMatcher().Match(liveInjured, templates);

        Assert.Equal(SurvivorHudState.Injured, result.State);
    }
}
