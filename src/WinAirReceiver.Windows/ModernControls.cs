// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace WinAirReceiver.Windows;

internal static class ModernPalette
{
    public static readonly Color WindowBg = Color.FromArgb(241, 245, 249);
    public static readonly Color CardBg = Color.White;
    public static readonly Color CardBorder = Color.FromArgb(226, 232, 240);
    public static readonly Color CardShadow = Color.FromArgb(14, 15, 23, 42);

    public static readonly Color InputBg = Color.White;
    public static readonly Color InputReadOnlyBg = Color.FromArgb(248, 250, 252);
    public static readonly Color InputBorder = Color.FromArgb(203, 213, 225);
    public static readonly Color InputFocusBorder = Color.FromArgb(13, 148, 136);

    public static readonly Color Accent = Color.FromArgb(13, 148, 136);
    public static readonly Color AccentHover = Color.FromArgb(15, 118, 110);
    public static readonly Color AccentPressed = Color.FromArgb(17, 94, 89);
    public static readonly Color AccentSoft = Color.FromArgb(240, 253, 250);
    public static readonly Color AccentSoftBorder = Color.FromArgb(153, 246, 228);
    public static readonly Color AccentInk = Color.FromArgb(15, 118, 110);

    public static readonly Color SecondaryBg = Color.FromArgb(248, 250, 252);
    public static readonly Color SecondaryHover = Color.FromArgb(226, 232, 240);
    public static readonly Color SecondaryPressed = Color.FromArgb(203, 213, 225);
    public static readonly Color SecondaryBorder = Color.FromArgb(203, 213, 225);

    public static readonly Color Ink = Color.FromArgb(15, 23, 42);
    public static readonly Color InkSecondary = Color.FromArgb(51, 65, 85);
    public static readonly Color InkMuted = Color.FromArgb(100, 116, 139);
    public static readonly Color InkDisabled = Color.FromArgb(148, 163, 184);

    public static readonly Color OkSoft = Color.FromArgb(220, 252, 231);
    public static readonly Color OkDot = Color.FromArgb(22, 163, 74);
    public static readonly Color OkInk = Color.FromArgb(21, 128, 61);

    public static readonly Color DangerSoft = Color.FromArgb(254, 226, 226);
    public static readonly Color DangerHover = Color.FromArgb(254, 202, 202);
    public static readonly Color DangerBorder = Color.FromArgb(252, 165, 165);
    public static readonly Color DangerInk = Color.FromArgb(185, 28, 28);

    public static readonly Color NeutralPill = Color.FromArgb(241, 245, 249);
    public static readonly Color NeutralDot = Color.FromArgb(148, 163, 184);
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
                using var fill = new SolidBrush(Color.FromArgb(140, 255, 255, 255));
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
