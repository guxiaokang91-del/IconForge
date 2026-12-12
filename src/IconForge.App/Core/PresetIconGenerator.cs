using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IconForge.App.Core;

public sealed record PresetIconInfo(string Id, string Name, string Tag, string IcoPath, BitmapSource Preview);

public static class PresetIconGenerator
{
    public static List<PresetIconInfo> EnsurePresetsGenerated()
    {
        var specs = new (string Id, string Name, string Tag, Action<DrawingContext> Draw)[]
        {
            ("cyber-core", "赛博核心", "REACTOR", DrawCyberCore),
            ("quantum-cube", "量子魔方", "QUANTUM", DrawQuantumCube),
            ("neon-shield", "霓虹护盾", "SEC-OPS", DrawNeonShield),
            ("terminal-pulse", "终端脉冲", "SHELL", DrawTerminalPulse),
            ("plasma-star", "等离子星核", "NOVA", DrawPlasmaStar),
            ("neural-node", "神经节点", "AI-NET", DrawNeuralNode),
            ("stealth-vault", "暗影金库", "LOCKED", DrawStealthVault),
            ("matrix-chip", "矩阵芯片", "SILICON", DrawMatrixChip),
        };

        var result = new List<PresetIconInfo>();
        foreach (var (id, name, tag, draw) in specs)
        {
            string icoPath = Path.Combine(IconForgePaths.PresetsDir, $"{id}.ico");
            BitmapSource bmp = RenderPresetBitmap(draw);
            if (!File.Exists(icoPath))
            {
                IcoConverter.SaveBitmapSourceAsIco(bmp, icoPath);
            }
            result.Add(new PresetIconInfo(id, name, tag, icoPath, bmp));
        }

        return result;
    }

    private static BitmapSource RenderPresetBitmap(Action<DrawingContext> drawAction)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            drawAction(dc);
        }

        var rtb = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private static void DrawBaseBadge(DrawingContext dc, Color accent, Color secondary)
    {
        var bg = new LinearGradientBrush(
            Color.FromRgb(11, 18, 34),
            Color.FromRgb(18, 28, 52),
            new Point(0, 0),
            new Point(1, 1));

        var borderBrush = new LinearGradientBrush(accent, secondary, new Point(0, 0), new Point(1, 1));
        var rect = new Rect(14, 14, 228, 228);

        // Soft outer glow
        var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(65, accent.R, accent.G, accent.B)), 12);
        dc.DrawRoundedRectangle(null, glowPen, new Rect(16, 16, 224, 224), 48, 48);

        // Main obsidian tile
        dc.DrawRoundedRectangle(bg, new Pen(borderBrush, 6), rect, 48, 48);

        // Inner subtle highlight frame
        var innerPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)), 2);
        dc.DrawRoundedRectangle(null, innerPen, new Rect(26, 26, 204, 204), 38, 38);

        // Radial ambient core glow
        var radial = new RadialGradientBrush(
            Color.FromArgb(75, accent.R, accent.G, accent.B),
            Color.FromArgb(0, accent.R, accent.G, accent.B));
        dc.DrawEllipse(radial, null, new Point(128, 128), 96, 96);
    }

    private static void DrawCyberCore(DrawingContext dc)
    {
        Color cyan = Color.FromRgb(0, 240, 255);
        Color blue = Color.FromRgb(59, 130, 246);
        DrawBaseBadge(dc, cyan, blue);

        var hex = CreatePolygon(128, 128, 66, 6, -Math.PI / 6);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(40, 0, 240, 255)), new Pen(new SolidColorBrush(cyan), 7), hex);

        var innerHex = CreatePolygon(128, 128, 36, 6, -Math.PI / 6);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(140, 0, 240, 255)), new Pen(Brushes.White, 3), innerHex);

        dc.DrawEllipse(Brushes.White, null, new Point(128, 128), 11, 11);
    }

    private static void DrawQuantumCube(DrawingContext dc)
    {
        Color violet = Color.FromRgb(168, 85, 247);
        Color cyan = Color.FromRgb(0, 240, 255);
        DrawBaseBadge(dc, violet, cyan);

        var top = CreatePath([new(128, 56), new(192, 92), new(128, 128), new(64, 92)]);
        var left = CreatePath([new(64, 92), new(128, 128), new(128, 200), new(64, 164)]);
        var right = CreatePath([new(192, 92), new(128, 128), new(128, 200), new(192, 164)]);

        var pen = new Pen(new SolidColorBrush(cyan), 5) { LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(170, 0, 240, 255)), pen, top);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(140, 139, 92, 246)), pen, left);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(110, 88, 28, 135)), pen, right);
    }

    private static void DrawNeonShield(DrawingContext dc)
    {
        Color emerald = Color.FromRgb(16, 185, 129);
        Color cyan = Color.FromRgb(6, 182, 212);
        DrawBaseBadge(dc, emerald, cyan);

        var shield = CreatePath([
            new(128, 52),
            new(186, 76),
            new(180, 144),
            new(128, 202),
            new(76, 144),
            new(70, 76)
        ]);
        dc.DrawGeometry(
            new SolidColorBrush(Color.FromArgb(70, 16, 185, 129)),
            new Pen(new SolidColorBrush(emerald), 7) { LineJoin = PenLineJoin.Round },
            shield);

        var checkPen = new Pen(Brushes.White, 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawLine(checkPen, new Point(100, 128), new Point(120, 148));
        dc.DrawLine(checkPen, new Point(120, 148), new Point(160, 102));
    }

    private static void DrawTerminalPulse(DrawingContext dc)
    {
        Color cyan = Color.FromRgb(34, 211, 238);
        Color emerald = Color.FromRgb(52, 211, 153);
        DrawBaseBadge(dc, cyan, emerald);

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(120, 4, 12, 24)),
            new Pen(new SolidColorBrush(cyan), 5),
            new Rect(52, 66, 152, 124), 18, 18);

        var promptPen = new Pen(new SolidColorBrush(emerald), 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(promptPen, new Point(78, 106), new Point(108, 128));
        dc.DrawLine(promptPen, new Point(108, 128), new Point(78, 150));
        dc.DrawLine(new Pen(Brushes.White, 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            new Point(126, 150), new Point(174, 150));
    }

    private static void DrawPlasmaStar(DrawingContext dc)
    {
        Color amber = Color.FromRgb(251, 191, 36);
        Color orange = Color.FromRgb(249, 115, 22);
        DrawBaseBadge(dc, amber, orange);

        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 251, 191, 36)), 5), new Point(128, 128), 66, 66);

        var star = CreatePath([
            new(128, 52), new(146, 110),
            new(204, 128), new(146, 146),
            new(128, 204), new(110, 146),
            new(52, 128), new(110, 110)
        ]);
        dc.DrawGeometry(
            new LinearGradientBrush(Colors.White, amber, new Point(0, 0), new Point(1, 1)),
            new Pen(new SolidColorBrush(orange), 4),
            star);
    }

    private static void DrawNeuralNode(DrawingContext dc)
    {
        Color pink = Color.FromRgb(236, 72, 153);
        Color cyan = Color.FromRgb(56, 189, 248);
        DrawBaseBadge(dc, pink, cyan);

        Point[] pts = [new(128, 66), new(74, 112), new(182, 112), new(90, 178), new(166, 178), new(128, 128)];
        var linePen = new Pen(new SolidColorBrush(Color.FromArgb(180, 56, 189, 248)), 5);
        int[,] edges = { { 0, 1 }, { 0, 2 }, { 1, 3 }, { 2, 4 }, { 3, 4 }, { 0, 5 }, { 1, 5 }, { 2, 5 }, { 3, 5 }, { 4, 5 } };
        for (int i = 0; i < edges.GetLength(0); i++)
            dc.DrawLine(linePen, pts[edges[i, 0]], pts[edges[i, 1]]);

        for (int i = 0; i < pts.Length; i++)
        {
            Brush fill = i == 5 ? Brushes.White : new SolidColorBrush(i % 2 == 0 ? pink : cyan);
            dc.DrawEllipse(fill, new Pen(Brushes.White, 3), pts[i], i == 5 ? 16 : 12, i == 5 ? 16 : 12);
        }
    }

    private static void DrawStealthVault(DrawingContext dc)
    {
        Color rose = Color.FromRgb(244, 63, 94);
        Color violet = Color.FromRgb(139, 92, 246);
        DrawBaseBadge(dc, rose, violet);

        // Shackle
        var arcPen = new Pen(new SolidColorBrush(rose), 12) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawEllipse(null, arcPen, new Point(128, 102), 34, 34);

        // Lock body
        dc.DrawRoundedRectangle(
            new LinearGradientBrush(Color.FromRgb(35, 16, 36), Color.FromRgb(75, 18, 48), 45),
            new Pen(new SolidColorBrush(rose), 6),
            new Rect(72, 108, 112, 86), 18, 18);

        dc.DrawEllipse(Brushes.White, null, new Point(128, 144), 11, 11);
        dc.DrawLine(new Pen(Brushes.White, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            new Point(128, 148), new Point(128, 170));
    }

    private static void DrawMatrixChip(DrawingContext dc)
    {
        Color sky = Color.FromRgb(56, 189, 248);
        Color indigo = Color.FromRgb(99, 102, 241);
        DrawBaseBadge(dc, sky, indigo);

        var pinPen = new Pen(new SolidColorBrush(sky), 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (int i = 0; i < 4; i++)
        {
            double pos = 86 + i * 28;
            dc.DrawLine(pinPen, new Point(pos, 52), new Point(pos, 74));
            dc.DrawLine(pinPen, new Point(pos, 182), new Point(pos, 204));
            dc.DrawLine(pinPen, new Point(52, pos), new Point(74, pos));
            dc.DrawLine(pinPen, new Point(182, pos), new Point(204, pos));
        }

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(140, 15, 23, 42)),
            new Pen(new SolidColorBrush(sky), 6),
            new Rect(74, 74, 108, 108), 18, 18);

        dc.DrawRoundedRectangle(
            new LinearGradientBrush(sky, indigo, 45),
            null,
            new Rect(100, 100, 56, 56), 10, 10);
    }

    private static StreamGeometry CreatePolygon(double cx, double cy, double r, int sides, double startAngle)
    {
        var pts = new Point[sides];
        for (int i = 0; i < sides; i++)
        {
            double a = startAngle + i * (2 * Math.PI / sides);
            pts[i] = new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }
        return CreatePath(pts);
    }

    private static StreamGeometry CreatePath(Point[] pts)
    {
        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(pts[0], isFilled: true, isClosed: true);
        for (int i = 1; i < pts.Length; i++)
            ctx.LineTo(pts[i], isStroked: true, isSmoothJoin: false);
        g.Freeze();
        return g;
    }
}
