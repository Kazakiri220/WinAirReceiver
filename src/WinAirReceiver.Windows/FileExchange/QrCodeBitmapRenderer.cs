// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileExchange;

internal static class QrCodeBitmapRenderer
{
    public static Bitmap Render(QrCodeMatrix matrix, int targetSize = 188, int borderModules = 3)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var totalModules = matrix.Size + (borderModules * 2);
        var scale = Math.Max(3, targetSize / totalModules);
        var bitmapSize = totalModules * scale;
        var bitmap = new Bitmap(bitmapSize, bitmapSize);

        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);
        using var darkBrush = new SolidBrush(Color.FromArgb(15, 23, 42));
        for (var y = 0; y < matrix.Size; y++)
        {
            for (var x = 0; x < matrix.Size; x++)
            {
                if (matrix.GetModule(x, y))
                {
                    graphics.FillRectangle(
                        darkBrush,
                        (x + borderModules) * scale,
                        (y + borderModules) * scale,
                        scale,
                        scale);
                }
            }
        }

        return bitmap;
    }
}
