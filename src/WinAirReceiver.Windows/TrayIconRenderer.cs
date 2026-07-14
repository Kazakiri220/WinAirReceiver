// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace WinAirReceiver.Windows;

internal static class TrayIconRenderer
{
    public static Icon CreateIcon(ReceiverUiVisualState state)
    {
        using var bitmap = new Bitmap(16, 16);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        var color = state switch
        {
            ReceiverUiVisualState.Waiting => Color.FromArgb(0x2f, 0x80, 0xed),
            ReceiverUiVisualState.Playing => Color.FromArgb(0x27, 0xae, 0x60),
            ReceiverUiVisualState.Fault => Color.FromArgb(0xeb, 0x57, 0x57),
            _ => Color.FromArgb(0x82, 0x8a, 0x96)
        };

        using var shadowBrush = new SolidBrush(Color.FromArgb(64, Color.Black));
        graphics.FillEllipse(shadowBrush, 3, 4, 11, 11);
        using var brush = new SolidBrush(color);
        graphics.FillEllipse(brush, 2, 2, 11, 11);
        using var pen = new Pen(Color.White, 1);
        graphics.DrawEllipse(pen, 2, 2, 11, 11);

        if (state == ReceiverUiVisualState.Playing)
        {
            using var triangleBrush = new SolidBrush(Color.White);
            Point[] points = [new(7, 5), new(7, 10), new(11, 7)];
            graphics.FillPolygon(triangleBrush, points);
        }
        else if (state == ReceiverUiVisualState.Fault)
        {
            using var faultPen = new Pen(Color.White, 2);
            graphics.DrawLine(faultPen, 6, 5, 10, 9);
            graphics.DrawLine(faultPen, 10, 5, 6, 9);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var icon = Icon.FromHandle(handle);
            return (Icon)icon.Clone();
        }
        finally
        {
            _ = DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
