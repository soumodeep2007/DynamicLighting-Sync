using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WinForms = System.Windows.Forms;
using WinColor = Windows.UI.Color;

namespace DynamicLightingSync;

/// <summary>
/// Lazy managed Screen Sync engine using System.Drawing.Graphics.CopyFromScreen.
/// Includes automatic top/bottom letterbox black-bar cropping, gentle gamma/vibrance boost,
/// and immediate disposal on Stop()/Dispose().
/// </summary>
public sealed class ScreenSyncEngine : ILightingEngine
{
    private const int GridW = 64;
    private const int GridH = 36;

    private readonly LampManager _lampManager;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<string, WinColor[]>? _onTelemetry;

    private CancellationTokenSource? _cts;
    private Task? _worker;

    public ScreenSyncEngine(
        LampManager lampManager,
        Func<AppSettings> getSettings,
        Action<string, WinColor[]>? onTelemetry = null)
    {
        _lampManager = lampManager;
        _getSettings = getSettings;
        _onTelemetry = onTelemetry;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _worker = Task.Run(() => RunLoop(token), token);
    }

    public void Stop()
    {
        if (_cts == null) return;
        try { _cts.Cancel(); } catch { }
        try { _worker?.Wait(600); } catch { }
    }

    private void RunLoop(CancellationToken ct)
    {
        Bitmap? fullBmp = null;
        Graphics? fullG = null;
        Bitmap? smallBmp = null;
        Graphics? smallG = null;
        double[] prevR = Array.Empty<double>();
        double[] prevG = Array.Empty<double>();
        double[] prevB = Array.Empty<double>();
        byte[] gridRgb = new byte[GridW * GridH * 3];
        int lastW = 0, lastH = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var bounds = WinForms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                    if (bounds.Width <= 0 || bounds.Height <= 0)
                    {
                        if (ct.WaitHandle.WaitOne(300)) break;
                        continue;
                    }

                    if (fullBmp == null || lastW != bounds.Width || lastH != bounds.Height)
                    {
                        fullG?.Dispose();
                        fullBmp?.Dispose();
                        smallG?.Dispose();
                        smallBmp?.Dispose();

                        lastW = bounds.Width;
                        lastH = bounds.Height;
                        fullBmp = new Bitmap(lastW, lastH, PixelFormat.Format24bppRgb);
                        fullG = Graphics.FromImage(fullBmp);
                        smallBmp = new Bitmap(GridW, GridH, PixelFormat.Format24bppRgb);
                        smallG = Graphics.FromImage(smallBmp);
                        smallG.InterpolationMode = InterpolationMode.Low;
                        smallG.CompositingQuality = CompositingQuality.HighSpeed;
                    }

                    fullG!.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    smallG!.DrawImage(fullBmp, 0, 0, GridW, GridH);

                    var rect = new Rectangle(0, 0, GridW, GridH);
                    var bmpData = smallBmp!.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                    try
                    {
                        int stride = bmpData.Stride;
                        byte[] rowBuf = new byte[GridW * 3];
                        for (int y = 0; y < GridH; y++)
                        {
                            IntPtr rowPtr = bmpData.Scan0 + y * stride;
                            Marshal.Copy(rowPtr, rowBuf, 0, GridW * 3);
                            int dstBase = y * GridW * 3;
                            for (int x = 0; x < GridW; x++)
                            {
                                int s = x * 3;
                                int d = dstBase + s;
                                gridRgb[d] = rowBuf[s + 2];
                                gridRgb[d + 1] = rowBuf[s + 1];
                                gridRgb[d + 2] = rowBuf[s];
                            }
                        }
                    }
                    finally
                    {
                        smallBmp.UnlockBits(bmpData);
                    }

                    // Automatic top/bottom letterbox black-bar cropping (for 21:9 movies / YouTube).
                    int activeTop = 0;
                    int activeBottom = GridH - 1;
                    while (activeTop < 10 && RowAvgLum(gridRgb, activeTop) < 12.0) activeTop++;
                    while (activeBottom > GridH - 11 && RowAvgLum(gridRgb, activeBottom) < 12.0) activeBottom--;
                    if (activeBottom <= activeTop + 4) { activeTop = 0; activeBottom = GridH - 1; }

                    var settings = _getSettings();
                    var zones = _lampManager.Zones;
                    int count = zones.Count;

                    if (count > 0)
                    {
                        if (prevR.Length != count)
                        {
                            prevR = new double[count];
                            prevG = new double[count];
                            prevB = new double[count];
                        }

                        double sat = Math.Clamp(settings.ScreenSaturation, 0.5, 2.5);
                        double smooth = Math.Clamp(settings.ScreenSmoothing, 0.0, 0.95);
                        double alpha = 1.0 - smooth;
                        var frame = new WinColor[count];

                        for (int i = 0; i < count; i++)
                        {
                            int cx = Math.Clamp((int)Math.Round(zones[i].NormX * (GridW - 1)), 0, GridW - 1);
                            int cy = Math.Clamp(activeTop + (int)Math.Round(zones[i].NormY * (activeBottom - activeTop)), activeTop, activeBottom);

                            double sr = 0, sg = 0, sb = 0;
                            int samples = 0;
                            for (int dy = -2; dy <= 2; dy++)
                            {
                                int yy = Math.Clamp(cy + dy, activeTop, activeBottom);
                                for (int dx = -2; dx <= 2; dx++)
                                {
                                    int xx = Math.Clamp(cx + dx, 0, GridW - 1);
                                    int off = (yy * GridW + xx) * 3;
                                    sr += gridRgb[off];
                                    sg += gridRgb[off + 1];
                                    sb += gridRgb[off + 2];
                                    samples++;
                                }
                            }

                            sr /= samples;
                            sg /= samples;
                            sb /= samples;

                            // Contrast power curve (1.35) + saturation/vibrance boost
                            double gr = Math.Pow(Math.Clamp(sr / 255.0, 0.0, 1.0), 1.35) * 255.0;
                            double gg = Math.Pow(Math.Clamp(sg / 255.0, 0.0, 1.0), 1.35) * 255.0;
                            double gb = Math.Pow(Math.Clamp(sb / 255.0, 0.0, 1.0), 1.35) * 255.0;

                            double lum = 0.2126 * gr + 0.7152 * gg + 0.0722 * gb;
                            double br = Math.Clamp(lum + (gr - lum) * sat, 0.0, 255.0);
                            double bg = Math.Clamp(lum + (gg - lum) * sat, 0.0, 255.0);
                            double bb = Math.Clamp(lum + (gb - lum) * sat, 0.0, 255.0);

                            prevR[i] = prevR[i] * (1.0 - alpha) + br * alpha;
                            prevG[i] = prevG[i] * (1.0 - alpha) + bg * alpha;
                            prevB[i] = prevB[i] * (1.0 - alpha) + bb * alpha;

                            frame[i] = WinColor.FromArgb(
                                255,
                                (byte)Math.Clamp((int)Math.Round(prevR[i]), 0, 255),
                                (byte)Math.Clamp((int)Math.Round(prevG[i]), 0, 255),
                                (byte)Math.Clamp((int)Math.Round(prevB[i]), 0, 255));
                        }

                        _lampManager.ApplyColors(frame, settings.MasterBrightness);
                        string cropNote = (activeTop > 0 || activeBottom < GridH - 1) ? $" [Crop {activeTop}..{activeBottom}]" : "";
                        _onTelemetry?.Invoke($"Screen Sync Active ({lastW}x{lastH} -> {GridW}x{GridH}){cropNote}", frame);
                    }
                }
                catch
                {
                    _onTelemetry?.Invoke("Screen Sync Paused (Display Sleep / Protected)", Array.Empty<WinColor>());
                    if (ct.WaitHandle.WaitOne(350)) break;
                    continue;
                }

                if (ct.WaitHandle.WaitOne(33)) break;
            }
        }
        finally
        {
            smallG?.Dispose();
            smallBmp?.Dispose();
            fullG?.Dispose();
            fullBmp?.Dispose();
        }
    }

    private static double RowAvgLum(byte[] gridRgb, int y)
    {
        double sum = 0;
        int rowBase = y * GridW * 3;
        for (int x = 0; x < GridW; x++)
        {
            int o = rowBase + x * 3;
            sum += 0.2126 * gridRgb[o] + 0.7152 * gridRgb[o + 1] + 0.0722 * gridRgb[o + 2];
        }
        return sum / GridW;
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
        _cts = null;
    }
}
