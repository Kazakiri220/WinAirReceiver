// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

namespace WinAirReceiver.Windows;

internal static class ModernPalette
{
    public const string AutoTheme = "auto";
    public const string LightTheme = "light";
    public const string DarkTheme = "dark";
    private static string currentPreference = AutoTheme;

    static ModernPalette()
    {
        ApplyColors(IsSystemDarkMode());
    }

    public static event EventHandler? ThemeChanged;

    public static bool IsDark { get; private set; }

    public static Color WindowBg { get; private set; }
    public static Color CardBg { get; private set; }
    public static Color CardBorder { get; private set; }
    public static Color CardShadow { get; private set; }

    public static Color InputBg { get; private set; }
    public static Color InputReadOnlyBg { get; private set; }
    public static Color InputBorder { get; private set; }
    public static Color InputFocusBorder { get; private set; }

    public static Color Accent { get; private set; }
    public static Color AccentHover { get; private set; }
    public static Color AccentPressed { get; private set; }
    public static Color AccentSoft { get; private set; }
    public static Color AccentSoftBorder { get; private set; }
    public static Color AccentInk { get; private set; }

    public static Color SecondaryBg { get; private set; }
    public static Color SecondaryHover { get; private set; }
    public static Color SecondaryPressed { get; private set; }
    public static Color SecondaryBorder { get; private set; }

    public static Color Ink { get; private set; }
    public static Color InkSecondary { get; private set; }
    public static Color InkMuted { get; private set; }
    public static Color InkDisabled { get; private set; }

    public static Color OkSoft { get; private set; }
    public static Color OkDot { get; private set; }
    public static Color OkInk { get; private set; }

    public static Color DangerSoft { get; private set; }
    public static Color DangerHover { get; private set; }
    public static Color DangerBorder { get; private set; }
    public static Color DangerInk { get; private set; }

    public static Color NeutralPill { get; private set; }
    public static Color NeutralDot { get; private set; }

    public static string NormalizePreference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return AutoTheme;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, LightTheme, StringComparison.OrdinalIgnoreCase))
        {
            return LightTheme;
        }

        if (string.Equals(trimmed, DarkTheme, StringComparison.OrdinalIgnoreCase))
        {
            return DarkTheme;
        }

        return AutoTheme;
    }

    public static void ApplyTheme(string? preference)
    {
        var normalized = NormalizePreference(preference);
        var nextDark = normalized switch
        {
            DarkTheme => true,
            LightTheme => false,
            _ => IsSystemDarkMode()
        };

        var changed = !string.Equals(currentPreference, normalized, StringComparison.Ordinal) || nextDark != IsDark;
        currentPreference = normalized;
        ApplyColors(nextDark);
        if (changed)
        {
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static void ApplyColors(bool dark)
    {
        IsDark = dark;
        if (dark)
        {
            WindowBg = Color.FromArgb(15, 20, 26);
            CardBg = Color.FromArgb(24, 31, 40);
            CardBorder = Color.FromArgb(45, 55, 72);
            CardShadow = Color.FromArgb(60, 0, 0, 0);

            InputBg = Color.FromArgb(18, 24, 32);
            InputReadOnlyBg = Color.FromArgb(20, 27, 36);
            InputBorder = Color.FromArgb(56, 68, 84);
            InputFocusBorder = Color.FromArgb(20, 184, 166);

            Accent = Color.FromArgb(13, 148, 136);
            AccentHover = Color.FromArgb(20, 184, 166);
            AccentPressed = Color.FromArgb(15, 118, 110);
            AccentSoft = Color.FromArgb(19, 46, 46);
            AccentSoftBorder = Color.FromArgb(17, 94, 89);
            AccentInk = Color.FromArgb(94, 234, 212);

            SecondaryBg = Color.FromArgb(30, 39, 50);
            SecondaryHover = Color.FromArgb(42, 53, 68);
            SecondaryPressed = Color.FromArgb(51, 65, 85);
            SecondaryBorder = Color.FromArgb(56, 68, 84);

            Ink = Color.FromArgb(241, 245, 249);
            InkSecondary = Color.FromArgb(203, 213, 225);
            InkMuted = Color.FromArgb(148, 163, 184);
            InkDisabled = Color.FromArgb(100, 116, 139);

            OkSoft = Color.FromArgb(20, 48, 34);
            OkDot = Color.FromArgb(34, 197, 94);
            OkInk = Color.FromArgb(74, 222, 128);

            DangerSoft = Color.FromArgb(59, 24, 28);
            DangerHover = Color.FromArgb(76, 29, 36);
            DangerBorder = Color.FromArgb(153, 27, 27);
            DangerInk = Color.FromArgb(248, 113, 113);

            NeutralPill = Color.FromArgb(30, 41, 59);
            NeutralDot = Color.FromArgb(148, 163, 184);
        }
        else
        {
            WindowBg = Color.FromArgb(241, 245, 249);
            CardBg = Color.White;
            CardBorder = Color.FromArgb(226, 232, 240);
            CardShadow = Color.FromArgb(14, 15, 23, 42);

            InputBg = Color.White;
            InputReadOnlyBg = Color.FromArgb(248, 250, 252);
            InputBorder = Color.FromArgb(203, 213, 225);
            InputFocusBorder = Color.FromArgb(13, 148, 136);

            Accent = Color.FromArgb(13, 148, 136);
            AccentHover = Color.FromArgb(15, 118, 110);
            AccentPressed = Color.FromArgb(17, 94, 89);
            AccentSoft = Color.FromArgb(240, 253, 250);
            AccentSoftBorder = Color.FromArgb(153, 246, 228);
            AccentInk = Color.FromArgb(15, 118, 110);

            SecondaryBg = Color.FromArgb(248, 250, 252);
            SecondaryHover = Color.FromArgb(226, 232, 240);
            SecondaryPressed = Color.FromArgb(203, 213, 225);
            SecondaryBorder = Color.FromArgb(203, 213, 225);

            Ink = Color.FromArgb(15, 23, 42);
            InkSecondary = Color.FromArgb(51, 65, 85);
            InkMuted = Color.FromArgb(100, 116, 139);
            InkDisabled = Color.FromArgb(148, 163, 184);

            OkSoft = Color.FromArgb(220, 252, 231);
            OkDot = Color.FromArgb(22, 163, 74);
            OkInk = Color.FromArgb(21, 128, 61);

            DangerSoft = Color.FromArgb(254, 226, 226);
            DangerHover = Color.FromArgb(254, 202, 202);
            DangerBorder = Color.FromArgb(252, 165, 165);
            DangerInk = Color.FromArgb(185, 28, 28);

            NeutralPill = Color.FromArgb(241, 245, 249);
            NeutralDot = Color.FromArgb(148, 163, 184);
        }
    }
}

internal static class ModernGraphics
{
    public static GraphicsPath CreateRoundedPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        var d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }

        var arc = new RectangleF(rect.X, rect.Y, d, d);
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - d;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - d;
        path.AddArc(arc, 0, 90);
        arc.X = rect.X;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void ConfigureHighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }
}

internal sealed class RoundedCardPanel : Panel
{
    public RoundedCardPanel()
    {
        DoubleBuffered = true;
        BackColor = ModernPalette.WindowBg;
        Padding = new Padding(LogicalToDeviceUnits(18));
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal float CornerRadius { get; set; } = 12f;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if (Width < 4 || Height < 4)
        {
            return;
        }

        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var radius = (float)LogicalToDeviceUnits((int)CornerRadius);
        var shadowRect = new RectangleF(1f, 2f, Width - 3f, Height - 4f);
        using (var shadowPath = ModernGraphics.CreateRoundedPath(shadowRect, radius))
        using (var shadowBrush = new SolidBrush(ModernPalette.CardShadow))
        {
            e.Graphics.FillPath(shadowBrush, shadowPath);
        }

        var cardRect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 3f);
        using var cardPath = ModernGraphics.CreateRoundedPath(cardRect, radius);
        using var fill = new SolidBrush(ModernPalette.CardBg);
        using var pen = new Pen(ModernPalette.CardBorder, 1f);
        e.Graphics.FillPath(fill, cardPath);
        e.Graphics.DrawPath(pen, cardPath);
    }
}

internal enum ModernButtonKind
{
    Primary,
    Secondary,
    Ghost,
    Danger
}

internal sealed class ModernButton : System.Windows.Forms.Control
{
    private bool hovered;
    private bool pressed;

    public ModernButton(ModernButtonKind kind = ModernButtonKind.Secondary)
    {
        Kind = kind;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Height = LogicalToDeviceUnits(32);
        var padX = LogicalToDeviceUnits(12);
        Padding = new Padding(padX, 0, padX, 0);
        BackColor = ModernPalette.CardBg;
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint
            | ControlStyles.SupportsTransparentBackColor
            | ControlStyles.ResizeRedraw,
            true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ModernButtonKind Kind { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal float CornerRadius { get; set; } = 8f;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var targetHeight = Math.Max(MinimumSize.Height, Height > 1 ? Height : LogicalToDeviceUnits(32));
        var measured = TextRenderer.MeasureText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            Font,
            new Size(int.MaxValue, targetHeight),
            TextFormatFlags.NoPrefix);
        var targetWidth = Math.Max(MinimumSize.Width, measured.Width + Padding.Horizontal + LogicalToDeviceUnits(6));
        return new Size(targetWidth, targetHeight);
    }

    [AllowNull]
    public override string Text
    {
        get => base.Text;
        set
        {
            var next = value ?? string.Empty;
            if (!string.Equals(base.Text, next, StringComparison.Ordinal))
            {
                base.Text = next;
                UpdateAutoSizeWidth();
                Invalidate();
            }
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateAutoSizeWidth();
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            pressed = true;
            Focus();
            Invalidate();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (pressed)
        {
            pressed = false;
            Invalidate();
        }

        base.OnMouseUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled)
        {
            hovered = false;
            pressed = false;
        }

        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var (bg, border, fg) = ResolveColors();
        var radius = (float)LogicalToDeviceUnits((int)CornerRadius);
        using var path = ModernGraphics.CreateRoundedPath(rect, radius);
        if (bg.A > 0)
        {
            using var brush = new SolidBrush(bg);
            e.Graphics.FillPath(brush, path);
        }

        if (border.A > 0)
        {
            using var pen = new Pen(border, 1f);
            e.Graphics.DrawPath(pen, path);
        }

        var inset = LogicalToDeviceUnits(4);
        var textRect = new Rectangle(inset, 0, Math.Max(1, Width - (inset * 2)), Height);
        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            textRect,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    internal void UpdateAutoSizeWidth()
    {
        if (!AutoSize)
        {
            return;
        }

        Size = GetPreferredSize(Size.Empty);
        Parent?.PerformLayout();
    }

    private (Color Bg, Color Border, Color Fg) ResolveColors()
    {
        if (!Enabled)
        {
            return Kind switch
            {
                ModernButtonKind.Ghost => (Color.Transparent, Color.Transparent, ModernPalette.InkDisabled),
                _ => (ModernPalette.NeutralPill, ModernPalette.CardBorder, ModernPalette.InkDisabled)
            };
        }

        return Kind switch
        {
            ModernButtonKind.Primary => (
                pressed ? ModernPalette.AccentPressed : (hovered ? ModernPalette.AccentHover : ModernPalette.Accent),
                Color.Transparent,
                Color.White),
            ModernButtonKind.Danger => (
                pressed ? ModernPalette.DangerHover : (hovered ? ModernPalette.DangerHover : ModernPalette.DangerSoft),
                ModernPalette.DangerBorder,
                ModernPalette.DangerInk),
            ModernButtonKind.Ghost => (
                pressed ? ModernPalette.SecondaryHover : (hovered ? ModernPalette.NeutralPill : ModernPalette.CardBg),
                hovered ? ModernPalette.SecondaryBorder : ModernPalette.CardBorder,
                ModernPalette.InkSecondary),
            _ => (
                pressed ? ModernPalette.SecondaryPressed : (hovered ? ModernPalette.SecondaryHover : ModernPalette.SecondaryBg),
                ModernPalette.SecondaryBorder,
                ModernPalette.Ink)
        };
    }
}

internal sealed class SegmentedTabBar : System.Windows.Forms.Control
{
    private readonly string[] labels = ["Exchange", "Now Playing", "Settings"];
    private int selectedIndex;
    private int hoverIndex = -1;
    private Font activeFont;

    public SegmentedTabBar()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Height = LogicalToDeviceUnits(36);
        BackColor = ModernPalette.CardBg;
        activeFont = new Font(Font, FontStyle.Bold);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        RecalculateSize();
    }

    public event EventHandler? SelectedIndexChanged;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var rects = ComputeSegmentWidths();
        var pad = LogicalToDeviceUnits(3);
        var gap = LogicalToDeviceUnits(2);
        var width = rects.Sum() + (pad * 2) + LogicalToDeviceUnits(2) + ((labels.Length - 1) * gap);
        return new Size(width, LogicalToDeviceUnits(36));
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            var clamped = Math.Clamp(value, 0, labels.Length - 1);
            if (selectedIndex != clamped)
            {
                selectedIndex = clamped;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    internal void SetLabels(string first, string second, string third)
    {
        labels[0] = first;
        labels[1] = second;
        labels[2] = third;
        RecalculateSize();
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        activeFont.Dispose();
        activeFont = new Font(Font, FontStyle.Bold);
        RecalculateSize();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            activeFont.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var idx = HitTest(e.Location);
        if (idx != hoverIndex)
        {
            hoverIndex = idx;
            Invalidate();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            var idx = HitTest(e.Location);
            if (idx >= 0)
            {
                SelectedIndex = idx;
            }
        }

        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var outerRadius = (float)LogicalToDeviceUnits(10);
        var pillRadius = (float)LogicalToDeviceUnits(8);
        using (var outerPath = ModernGraphics.CreateRoundedPath(outer, outerRadius))
        using (var bg = new SolidBrush(ModernPalette.WindowBg))
        using (var border = new Pen(ModernPalette.CardBorder, 1f))
        {
            e.Graphics.FillPath(bg, outerPath);
            e.Graphics.DrawPath(border, outerPath);
        }

        var rects = GetSegmentRects();
        for (var i = 0; i < labels.Length; i++)
        {
            var r = rects[i];
            if (i == selectedIndex)
            {
                using var pill = ModernGraphics.CreateRoundedPath(r, pillRadius);
                using var fill = new SolidBrush(ModernPalette.CardBg);
                using var border = new Pen(ModernPalette.CardBorder, 1f);
                e.Graphics.FillPath(fill, pill);
                e.Graphics.DrawPath(border, pill);
            }
            else if (i == hoverIndex)
            {
                using var pill = ModernGraphics.CreateRoundedPath(r, pillRadius);
                using var fill = new SolidBrush(ModernPalette.IsDark ? Color.FromArgb(35, 255, 255, 255) : Color.FromArgb(140, 255, 255, 255));
                e.Graphics.FillPath(fill, pill);
            }

            var fg = i == selectedIndex ? ModernPalette.AccentInk : ModernPalette.InkSecondary;
            TextRenderer.DrawText(
                e.Graphics,
                labels[i],
                i == selectedIndex ? activeFont : Font,
                Rectangle.Round(r),
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    private void RecalculateSize()
    {
        Size = GetPreferredSize(Size.Empty);
        Parent?.PerformLayout();
    }

    private int[] ComputeSegmentWidths()
    {
        var minSeg = LogicalToDeviceUnits(64);
        var padW = LogicalToDeviceUnits(18);
        var widths = new int[labels.Length];
        for (var i = 0; i < labels.Length; i++)
        {
            var measured = TextRenderer.MeasureText(labels[i], activeFont, new Size(int.MaxValue, Height), TextFormatFlags.NoPrefix);
            widths[i] = Math.Max(minSeg, measured.Width + padW);
        }

        return widths;
    }

    private RectangleF[] GetSegmentRects()
    {
        var rects = new RectangleF[labels.Length];
        var widths = ComputeSegmentWidths();
        var pad = (float)LogicalToDeviceUnits(3);
        var gap = (float)LogicalToDeviceUnits(2);
        var x = pad;
        var h = Height - (pad * 2f);
        for (var i = 0; i < labels.Length; i++)
        {
            rects[i] = new RectangleF(x, pad, widths[i], h);
            x += widths[i] + gap;
        }

        return rects;
    }

    private int HitTest(Point pt)
    {
        var rects = GetSegmentRects();
        for (var i = 0; i < rects.Length; i++)
        {
            if (rects[i].Contains(pt))
            {
                return i;
            }
        }

        return -1;
    }
}

internal sealed class StatusBadgePill : System.Windows.Forms.Control
{
    private Color pillBg = ModernPalette.NeutralPill;
    private Color dotColor = ModernPalette.NeutralDot;
    private Color textColor = ModernPalette.InkMuted;

    public StatusBadgePill()
    {
        DoubleBuffered = true;
        Height = LogicalToDeviceUnits(28);
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var height = LogicalToDeviceUnits(28);
        var measured = TextRenderer.MeasureText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            Font,
            new Size(LogicalToDeviceUnits(320), height),
            TextFormatFlags.NoPrefix);
        var dotAndPads = LogicalToDeviceUnits(35);
        var width = Math.Min(LogicalToDeviceUnits(220), Math.Max(LogicalToDeviceUnits(72), measured.Width + dotAndPads));
        return new Size(width, height);
    }

    internal void SetStatus(string text, Color bg, Color dot, Color fg)
    {
        var changed = !string.Equals(Text, text, StringComparison.Ordinal)
            || pillBg != bg
            || dotColor != dot
            || textColor != fg;
        if (!changed)
        {
            return;
        }

        base.Text = text;
        pillBg = bg;
        dotColor = dot;
        textColor = fg;
        UpdateWidth();
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateWidth();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = ModernGraphics.CreateRoundedPath(rect, Height / 2f);
        using var bgBrush = new SolidBrush(pillBg);
        e.Graphics.FillPath(bgBrush, path);

        var dotSize = (float)LogicalToDeviceUnits(7);
        var dotX = (float)LogicalToDeviceUnits(10);
        var dotY = (Height - dotSize) / 2f;
        using var dotBrush = new SolidBrush(dotColor);
        e.Graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);

        var textLeft = (int)(dotX + dotSize + LogicalToDeviceUnits(6));
        var rightPad = LogicalToDeviceUnits(10);
        var textRect = new Rectangle(textLeft, 0, Math.Max(1, Width - textLeft - rightPad), Height);
        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            textRect,
            textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void UpdateWidth()
    {
        Size = GetPreferredSize(Size.Empty);
        Parent?.PerformLayout();
    }
}

internal sealed class ModernTextBox : Panel
{
    private readonly TextBox inner;

    public ModernTextBox(bool readOnly = false)
    {
        inner = new TextBox
        {
            BorderStyle = BorderStyle.None,
            ReadOnly = readOnly,
            BackColor = readOnly ? ModernPalette.InputReadOnlyBg : ModernPalette.InputBg,
            ForeColor = ModernPalette.Ink,
            Anchor = AnchorStyles.Left | AnchorStyles.Right
        };

        DoubleBuffered = true;
        Height = LogicalToDeviceUnits(32);
        var padX = LogicalToDeviceUnits(10);
        Padding = new Padding(padX, 0, padX, 0);
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);

        inner.GotFocus += (_, _) => Invalidate();
        inner.LostFocus += (_, _) => Invalidate();
        inner.TextChanged += (_, e) => TextChanged?.Invoke(this, e);
        inner.KeyDown += (_, e) => InputKeyDown?.Invoke(this, e);
        Controls.Add(inner);
        LayoutInner();
    }

    public new event EventHandler? TextChanged;

    internal event KeyEventHandler? InputKeyDown;

    [AllowNull]
    public override string Text
    {
        get => inner.Text;
        set => inner.Text = value ?? string.Empty;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string PlaceholderText
    {
        get => inner.PlaceholderText;
        set => inner.PlaceholderText = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool ReadOnly
    {
        get => inner.ReadOnly;
        set
        {
            if (inner.ReadOnly != value)
            {
                inner.ReadOnly = value;
                inner.BackColor = value ? ModernPalette.InputReadOnlyBg : ModernPalette.InputBg;
                Invalidate();
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int MaxLength
    {
        get => inner.MaxLength;
        set => inner.MaxLength = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool UseSystemPasswordChar
    {
        get => inner.UseSystemPasswordChar;
        set => inner.UseSystemPasswordChar = value;
    }

    internal bool IsInputFocused => inner.Focused;

    internal void Clear() => inner.Clear();

    internal void ApplyTheme()
    {
        BackColor = ModernPalette.CardBg;
        inner.BackColor = inner.ReadOnly ? ModernPalette.InputReadOnlyBg : ModernPalette.InputBg;
        inner.ForeColor = ModernPalette.Ink;
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (inner is not null)
        {
            inner.Font = Font;
            Height = Math.Max(Height, inner.PreferredHeight + LogicalToDeviceUnits(10));
            LayoutInner();
        }
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        LayoutInner();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        inner.Focus();
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var bg = inner.ReadOnly ? ModernPalette.InputReadOnlyBg : ModernPalette.InputBg;
        var focused = inner.Focused && !inner.ReadOnly;
        var border = focused ? ModernPalette.InputFocusBorder : ModernPalette.InputBorder;
        var radius = (float)LogicalToDeviceUnits(8);
        using var path = ModernGraphics.CreateRoundedPath(rect, radius);
        using var fill = new SolidBrush(bg);
        using var pen = new Pen(border, focused ? 1.5f : 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);
    }

    private void LayoutInner()
    {
        if (inner is null)
        {
            return;
        }

        var minPad = LogicalToDeviceUnits(4);
        var y = Math.Max(minPad, (Height - inner.PreferredHeight) / 2);
        inner.SetBounds(Padding.Left, y, Math.Max(10, Width - Padding.Horizontal), inner.PreferredHeight);
    }
}

internal sealed class ModernToggle : System.Windows.Forms.Control
{
    private bool isChecked;
    private bool hovered;

    public ModernToggle()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Height = LogicalToDeviceUnits(26);
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public event EventHandler? CheckedChanged;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var height = Math.Max(MinimumSize.Height, Math.Max(LogicalToDeviceUnits(26), Font.Height + LogicalToDeviceUnits(6)));
        var measured = TextRenderer.MeasureText(
            string.IsNullOrEmpty(Text) ? " " : Text,
            Font,
            new Size(int.MaxValue, height),
            TextFormatFlags.NoPrefix);
        var width = Math.Max(MinimumSize.Width, measured.Width + LogicalToDeviceUnits(52));
        return new Size(width, height);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Checked
    {
        get => isChecked;
        set
        {
            if (isChecked != value)
            {
                isChecked = value;
                Invalidate();
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    [AllowNull]
    public override string Text
    {
        get => base.Text;
        set
        {
            var next = value ?? string.Empty;
            if (!string.Equals(base.Text, next, StringComparison.Ordinal))
            {
                base.Text = next;
                UpdateAutoSizeWidth();
                Invalidate();
            }
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateAutoSizeWidth();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (Enabled && e.Button == MouseButtons.Left)
        {
            Checked = !Checked;
        }

        base.OnMouseClick(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var trackW = (float)LogicalToDeviceUnits(36);
        var trackH = (float)LogicalToDeviceUnits(20);
        var trackY = (Height - trackH) / 2f;
        var trackRect = new RectangleF(1f, trackY, trackW, trackH);

        Color trackColor;
        if (!Enabled)
        {
            trackColor = isChecked ? ModernPalette.AccentSoftBorder : ModernPalette.CardBorder;
        }
        else if (isChecked)
        {
            trackColor = hovered ? ModernPalette.AccentHover : ModernPalette.Accent;
        }
        else
        {
            trackColor = hovered ? ModernPalette.InkMuted : ModernPalette.InputBorder;
        }

        using (var path = ModernGraphics.CreateRoundedPath(trackRect, trackH / 2f))
        using (var brush = new SolidBrush(trackColor))
        {
            e.Graphics.FillPath(brush, path);
        }

        var pad = (float)LogicalToDeviceUnits(2);
        var knobD = trackH - (pad * 2f);
        var knobX = isChecked ? trackRect.Right - knobD - pad : trackRect.Left + pad;
        var knobY = trackY + pad;
        using (var knobBrush = new SolidBrush(Color.White))
        {
            e.Graphics.FillEllipse(knobBrush, knobX, knobY, knobD, knobD);
        }

        var textLeft = LogicalToDeviceUnits(44);
        var textRect = new Rectangle(textLeft, 0, Math.Max(1, Width - textLeft), Height);
        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            textRect,
            Enabled ? ModernPalette.InkSecondary : ModernPalette.InkDisabled,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    internal void UpdateAutoSizeWidth()
    {
        if (!AutoSize)
        {
            return;
        }

        Size = GetPreferredSize(Size.Empty);
        Parent?.PerformLayout();
    }
}

internal sealed class ModernSelect : Panel
{
    public ModernSelect()
    {
        Combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = LogicalToDeviceUnits(22),
            BackColor = ModernPalette.InputBg,
            ForeColor = ModernPalette.Ink,
            Dock = DockStyle.Fill
        };
        Combo.DrawItem += DrawComboItem;

        DoubleBuffered = true;
        var selectPadX = LogicalToDeviceUnits(8);
        var selectPadY = LogicalToDeviceUnits(3);
        Padding = new Padding(selectPadX, selectPadY, selectPadX, selectPadY);
        Height = Math.Max(LogicalToDeviceUnits(32), Combo.PreferredHeight + Padding.Vertical);
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);

        Controls.Add(Combo);
    }

    internal ComboBox Combo { get; }

    internal void ApplyTheme()
    {
        BackColor = ModernPalette.CardBg;
        Combo.BackColor = ModernPalette.InputBg;
        Combo.ForeColor = ModernPalette.Ink;
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (Combo is not null)
        {
            Combo.Font = Font;
            Combo.ItemHeight = Math.Max(LogicalToDeviceUnits(22), Font.Height + LogicalToDeviceUnits(6));
            Height = Math.Max(LogicalToDeviceUnits(32), Combo.PreferredHeight + Padding.Vertical);
        }
    }

    private void DrawComboItem(object? sender, DrawItemEventArgs e)
    {
        var inDropDown = (e.State & DrawItemState.ComboBoxEdit) == 0;
        var selected = inDropDown && (e.State & DrawItemState.Selected) != 0;
        var bg = selected ? ModernPalette.AccentSoft : ModernPalette.InputBg;
        var fg = selected ? ModernPalette.AccentInk : ModernPalette.Ink;
        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, e.Bounds);
        if (e.Index >= 0 && e.Index < Combo.Items.Count)
        {
            var text = Combo.GetItemText(Combo.Items[e.Index]);
            var inset = LogicalToDeviceUnits(4);
            var textRect = new Rectangle(e.Bounds.X + inset, e.Bounds.Y, Math.Max(1, e.Bounds.Width - (inset * 2)), e.Bounds.Height);
            TextRenderer.DrawText(
                e.Graphics,
                text,
                Combo.Font,
                textRect,
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var radius = (float)LogicalToDeviceUnits(8);
        using var path = ModernGraphics.CreateRoundedPath(rect, radius);
        using var fill = new SolidBrush(ModernPalette.InputBg);
        using var pen = new Pen(ModernPalette.InputBorder, 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);
    }
}

internal sealed class ModernProgressBar : System.Windows.Forms.Control
{
    private int currentValue;

    public ModernProgressBar()
    {
        DoubleBuffered = true;
        Height = LogicalToDeviceUnits(8);
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Maximum { get; set; } = 1000;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => currentValue;
        set
        {
            var clamped = Math.Clamp(value, 0, Maximum);
            if (currentValue != clamped)
            {
                currentValue = clamped;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var track = new RectangleF(0f, 0f, Width - 1f, Height - 1f);
        using var trackPath = ModernGraphics.CreateRoundedPath(track, Height / 2f);
        using var trackBrush = new SolidBrush(ModernPalette.CardBorder);
        e.Graphics.FillPath(trackBrush, trackPath);

        if (currentValue <= 0 || Maximum <= 0)
        {
            return;
        }

        var fillW = Math.Max(Height, track.Width * ((float)currentValue / Maximum));
        var fillRect = new RectangleF(0f, 0f, Math.Min(track.Width, fillW), Height - 1f);
        using var fillPath = ModernGraphics.CreateRoundedPath(fillRect, Height / 2f);
        using var fillBrush = new SolidBrush(ModernPalette.Accent);
        e.Graphics.FillPath(fillBrush, fillPath);
    }
}

internal sealed class ModernSlider : System.Windows.Forms.Control
{
    private int minimum;
    private int maximum = 100;
    private int currentValue = 100;
    private bool mutedVisual;
    private bool dragging;
    private bool hovered;

    public ModernSlider()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Size = LogicalToDeviceUnits(new Size(180, 28));
        BackColor = ModernPalette.CardBg;
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw
            | ControlStyles.Selectable,
            true);
    }

    public event EventHandler? ValueChanged;

    public event EventHandler? ValueCommitted;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Minimum
    {
        get => minimum;
        set
        {
            minimum = value;
            if (maximum < minimum)
            {
                maximum = minimum;
            }

            Value = currentValue;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Maximum
    {
        get => maximum;
        set
        {
            maximum = Math.Max(minimum, value);
            Value = currentValue;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => currentValue;
        set
        {
            var clamped = Math.Clamp(value, minimum, maximum);
            if (currentValue != clamped)
            {
                currentValue = clamped;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool MutedVisual
    {
        get => mutedVisual;
        set
        {
            if (mutedVisual != value)
            {
                mutedVisual = value;
                Invalidate();
            }
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var w = Width > 0 ? Width : LogicalToDeviceUnits(180);
        return new Size(Math.Max(LogicalToDeviceUnits(100), w), LogicalToDeviceUnits(28));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Focus();
            dragging = true;
            Capture = true;
            SetValueFromX(e.X);
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            SetValueFromX(e.X);
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging && e.Button == MouseButtons.Left)
        {
            dragging = false;
            Capture = false;
            SetValueFromX(e.X);
            ValueCommitted?.Invoke(this, EventArgs.Empty);
        }

        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var delta = e.Delta > 0 ? 5 : -5;
        var prev = currentValue;
        Value = currentValue + delta;
        if (currentValue != prev)
        {
            ValueCommitted?.Invoke(this, EventArgs.Empty);
        }

        base.OnMouseWheel(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var pad = (float)LogicalToDeviceUnits(9);
        var trackH = (float)LogicalToDeviceUnits(6);
        var trackW = Math.Max(4f, Width - (pad * 2f));
        var trackY = (Height - trackH) / 2f;
        var trackRect = new RectangleF(pad, trackY, trackW, trackH);
        using (var trackPath = ModernGraphics.CreateRoundedPath(trackRect, trackH / 2f))
        using (var trackBrush = new SolidBrush(ModernPalette.CardBorder))
        {
            e.Graphics.FillPath(trackBrush, trackPath);
        }

        var span = Math.Max(1, maximum - minimum);
        var ratio = Math.Clamp((currentValue - minimum) / (float)span, 0f, 1f);
        var activeColor = mutedVisual ? ModernPalette.NeutralDot : ModernPalette.Accent;
        if (ratio > 0f)
        {
            var fillW = Math.Max(trackH, trackW * ratio);
            var fillRect = new RectangleF(pad, trackY, Math.Min(trackW, fillW), trackH);
            using var fillPath = ModernGraphics.CreateRoundedPath(fillRect, trackH / 2f);
            using var fillBrush = new SolidBrush(activeColor);
            e.Graphics.FillPath(fillBrush, fillPath);
        }

        var thumbDiameter = (float)LogicalToDeviceUnits(dragging || hovered ? 15 : 13);
        var thumbCx = pad + (trackW * ratio);
        var thumbRect = new RectangleF(
            thumbCx - (thumbDiameter / 2f),
            (Height - thumbDiameter) / 2f,
            thumbDiameter,
            thumbDiameter);
        using var thumbBrush = new SolidBrush(Color.White);
        using var thumbBorder = new Pen(activeColor, (float)Math.Max(1.5, LogicalToDeviceUnits(2)));
        e.Graphics.FillEllipse(thumbBrush, thumbRect);
        e.Graphics.DrawEllipse(thumbBorder, thumbRect);
    }

    private void SetValueFromX(int x)
    {
        var pad = (float)LogicalToDeviceUnits(9);
        var trackW = Math.Max(1f, Width - (pad * 2f));
        var ratio = Math.Clamp((x - pad) / trackW, 0f, 1f);
        Value = minimum + (int)Math.Round(ratio * (maximum - minimum), MidpointRounding.AwayFromZero);
    }
}

internal sealed class QrDisplayCard : System.Windows.Forms.Control
{
    private Image? qrImage;
    private string placeholderText = string.Empty;

    public QrDisplayCard()
    {
        DoubleBuffered = true;
        Size = LogicalToDeviceUnits(new Size(196, 196));
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Image? QrImage
    {
        get => qrImage;
        set
        {
            qrImage = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string PlaceholderText
    {
        get => placeholderText;
        set
        {
            if (!string.Equals(placeholderText, value, StringComparison.Ordinal))
            {
                placeholderText = value;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var rect = new RectangleF(1f, 1f, Width - 3f, Height - 3f);
        var radius = (float)LogicalToDeviceUnits(12);
        using var path = ModernGraphics.CreateRoundedPath(rect, radius);

        if (qrImage is not null)
        {
            using var fill = new SolidBrush(Color.White);
            using var border = new Pen(ModernPalette.CardBorder, 1f);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);

            var oldInterp = e.Graphics.InterpolationMode;
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            var pad = LogicalToDeviceUnits(10);
            var boxSize = Math.Min(Width, Height) - (pad * 2);
            var target = new Rectangle((Width - boxSize) / 2, (Height - boxSize) / 2, boxSize, boxSize);
            e.Graphics.DrawImage(qrImage, target);
            e.Graphics.InterpolationMode = oldInterp;
            return;
        }

        using var bg = new SolidBrush(ModernPalette.SecondaryBg);
        using var dashed = new Pen(ModernPalette.InputBorder, 1.5f) { DashStyle = DashStyle.Dash };
        e.Graphics.FillPath(bg, path);
        e.Graphics.DrawPath(dashed, path);

        // Draw crisp vector QR icon in the center
        var s = Math.Min(Width, Height) / 196f;
        var cx = Width / 2f;
        var topY = 44f * s;
        var iconSize = 48f * s;
        var leftX = cx - (iconSize / 2f);
        using var accentPen = new Pen(ModernPalette.Accent, 2.5f * s);
        using var mutedBrush = new SolidBrush(ModernPalette.InputBorder);
        DrawFinderBox(e.Graphics, accentPen, leftX, topY, 16f * s, 5f * s);
        DrawFinderBox(e.Graphics, accentPen, leftX + (32f * s), topY, 16f * s, 5f * s);
        DrawFinderBox(e.Graphics, accentPen, leftX, topY + (32f * s), 16f * s, 5f * s);
        e.Graphics.FillRectangle(mutedBrush, leftX + (22f * s), topY + (4f * s), 5f * s, 5f * s);
        e.Graphics.FillRectangle(mutedBrush, leftX + (22f * s), topY + (22f * s), 6f * s, 6f * s);
        e.Graphics.FillRectangle(mutedBrush, leftX + (34f * s), topY + (22f * s), 12f * s, 5f * s);
        e.Graphics.FillRectangle(mutedBrush, leftX + (24f * s), topY + (35f * s), 8f * s, 10f * s);
        e.Graphics.FillRectangle(mutedBrush, leftX + (37f * s), topY + (35f * s), 10f * s, 10f * s);

        var padX = (int)Math.Round(12f * s);
        var textTop = (int)Math.Round(106f * s);
        var textRect = new Rectangle(padX, textTop, Math.Max(1, Width - (padX * 2)), Math.Max(1, Height - textTop - (int)Math.Round(10f * s)));
        TextRenderer.DrawText(
            e.Graphics,
            placeholderText,
            Font,
            textRect,
            ModernPalette.InkMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    private static void DrawFinderBox(Graphics g, Pen pen, float x, float y, float size, float inset)
    {
        g.DrawRectangle(pen, x, y, size, size);
        using var innerBrush = new SolidBrush(ModernPalette.Accent);
        g.FillRectangle(innerBrush, x + inset, y + inset, size - (inset * 2f), size - (inset * 2f));
    }
}

internal sealed class ArtworkDisplayCard : System.Windows.Forms.Control
{
    private Image? artworkImage;

    public ArtworkDisplayCard()
    {
        DoubleBuffered = true;
        Size = LogicalToDeviceUnits(new Size(228, 228));
        BackColor = ModernPalette.CardBg;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Image? ArtworkImage
    {
        get => artworkImage;
        set
        {
            artworkImage = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        var radius = (float)LogicalToDeviceUnits(16);
        using var path = ModernGraphics.CreateRoundedPath(rect, radius);

        var oldClip = e.Graphics.Clip;
        e.Graphics.SetClip(path);

        if (artworkImage is not null)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(artworkImage, new Rectangle(0, 0, Width, Height));
        }
        else
        {
            using var grad = new LinearGradientBrush(
                new Rectangle(0, 0, Width, Height),
                Color.FromArgb(30, 41, 59),
                Color.FromArgb(15, 23, 42),
                LinearGradientMode.ForwardDiagonal);
            e.Graphics.FillRectangle(grad, 0, 0, Width, Height);

            var s = Math.Min(Width, Height) / 228f;
            var cx = Width / 2f;
            var cy = Height / 2f;
            using var ringPen = new Pen(Color.FromArgb(35, 255, 255, 255), 1.5f * s);
            e.Graphics.DrawEllipse(ringPen, cx - (64f * s), cy - (64f * s), 128f * s, 128f * s);
            e.Graphics.DrawEllipse(ringPen, cx - (44f * s), cy - (44f * s), 88f * s, 88f * s);

            // Clean geometric beamed musical note
            using var noteBrush = new SolidBrush(Color.FromArgb(45, 212, 191));
            using var stemPen = new Pen(Color.FromArgb(45, 212, 191), 4f * s)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            e.Graphics.FillEllipse(noteBrush, cx - (28f * s), cy + (12f * s), 20f * s, 16f * s);
            e.Graphics.FillEllipse(noteBrush, cx + (8f * s), cy + (6f * s), 20f * s, 16f * s);
            e.Graphics.DrawLine(stemPen, cx - (10f * s), cy + (18f * s), cx - (10f * s), cy - (22f * s));
            e.Graphics.DrawLine(stemPen, cx + (26f * s), cy + (12f * s), cx + (26f * s), cy - (28f * s));
            e.Graphics.DrawLine(stemPen, cx - (10f * s), cy - (22f * s), cx + (26f * s), cy - (28f * s));
        }

        e.Graphics.Clip = oldClip;
        using var border = new Pen(ModernPalette.CardBorder, 1f);
        e.Graphics.DrawPath(border, path);
    }
}
