using System.Runtime.InteropServices;
using WinColor = Windows.UI.Color;

namespace DynamicLightingSync;

public sealed class AudioSyncEngine : ILightingEngine
{
    private readonly LampManager _lampManager;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<string, double, WinColor[]>? _onTelemetry;

    private CancellationTokenSource? _cts;
    private Task? _worker;

    public AudioSyncEngine(
        LampManager lampManager,
        Func<AppSettings> getSettings,
        Action<string, double, WinColor[]>? onTelemetry = null)
    {
        _lampManager = lampManager;
        _getSettings = getSettings;
        _onTelemetry = onTelemetry;
    }

    public static IReadOnlyList<string> GetActivePlaybackDevices()
    {
        var list = new List<string> { "Auto", "Default" };
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            en.EnumAudioEndpoints(0, 1, out var col); // eRender, DEVICE_STATE_ACTIVE
            col.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                col.Item(i, out var dev);
                string name = GetDeviceName(dev);
                if (!string.IsNullOrWhiteSpace(name) && !list.Contains(name))
                    list.Add(name);
                Marshal.ReleaseComObject(dev);
            }
            Marshal.ReleaseComObject(col);
            Marshal.ReleaseComObject(en);
        }
        catch { }
        return list;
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
        try { _worker?.Wait(400); } catch { }
    }

    private void RunLoop(CancellationToken ct)
    {
        string currentFilter = "";
        LoopbackSession? session = null;
        double smoothLevel = 0.0;
        double smoothBass = 0.0;
        double huePhase = 0.0;
        double lowPassState = 0.0;
        int autoRescanCounter = 0;

        // Rolling 3-second peak window (~120 samples at 25ms) for Smart Auto-Gain.
        const int WindowSize = 120;
        var peakHistory = new double[WindowSize];
        int peakCursor = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var settings = _getSettings();
                string targetFilter = settings.AudioDeviceFilter;

                bool needReopen = session == null || !string.Equals(currentFilter, targetFilter, StringComparison.Ordinal);
                if (!needReopen && targetFilter == "Auto" && ++autoRescanCounter >= 90)
                {
                    autoRescanCounter = 0;
                    if (smoothLevel < 0.02)
                        needReopen = true;
                }

                if (needReopen)
                {
                    session?.Dispose();
                    session = null;
                    currentFilter = targetFilter;
                    Array.Clear(peakHistory, 0, peakHistory.Length);
                    smoothLevel = 0.0;
                    smoothBass = 0.0;
                    lowPassState = 0.0;

                    try
                    {
                        session = LoopbackSession.TryOpen(targetFilter);
                        session?.Flush();
                        _onTelemetry?.Invoke(session?.EndpointName ?? "No Active Audio Device", 0.0, Array.Empty<WinColor>());
                    }
                    catch
                    {
                        _onTelemetry?.Invoke("Audio Device Unavailable", 0.0, Array.Empty<WinColor>());
                    }
                }

                if (session == null)
                {
                    if (ct.WaitHandle.WaitOne(200)) break;
                    continue;
                }

                try
                {
                    var (rms, bassRms) = session.ReadAudioEnergy(ref lowPassState);
                    double sens = Math.Clamp(settings.AudioSensitivity, 0.2, 3.0);
                    double bassBoost = Math.Clamp(settings.AudioBassBoost, 0.5, 3.0);

                    double level;
                    double bass;

                    if (settings.AudioAutoGain)
                    {
                        peakHistory[peakCursor] = Math.Max(rms, bassRms);
                        peakCursor = (peakCursor + 1) % WindowSize;

                        double rollingPeak = 0.008; // noise floor so silence stays calm
                        for (int i = 0; i < WindowSize; i++)
                        {
                            if (peakHistory[i] > rollingPeak)
                                rollingPeak = peakHistory[i];
                        }

                        level = Math.Clamp((rms / rollingPeak) * 0.92 * sens, 0.0, 1.0);
                        bass = Math.Clamp((bassRms / rollingPeak) * 1.05 * sens * bassBoost, 0.0, 1.0);
                    }
                    else
                    {
                        level = Math.Clamp(rms * 6.5 * sens, 0.0, 1.0);
                        bass = Math.Clamp(bassRms * 8.0 * sens * bassBoost, 0.0, 1.0);
                    }

                    smoothLevel = Math.Max(level, smoothLevel * 0.78);
                    smoothBass = Math.Max(bass, smoothBass * 0.74);
                    huePhase += 0.03 + smoothBass * 0.08;

                    var frame = RenderAudioFrame(smoothLevel, smoothBass, huePhase, settings);
                    _onTelemetry?.Invoke(session.EndpointName, Math.Max(smoothLevel, smoothBass), frame);
                }
                catch
                {
                    session.Dispose();
                    session = null;
                }

                if (ct.WaitHandle.WaitOne(25)) break;
            }
        }
        finally
        {
            session?.Dispose();
        }
    }

    private WinColor[] RenderAudioFrame(double level, double bass, double phase, AppSettings settings)
    {
        var zones = _lampManager.Zones;
        int count = zones.Count;
        if (count == 0) return Array.Empty<WinColor>();

        var lowCol = ManualEffectsEngine.ParseHex(settings.AudioLowColorHex, WinColor.FromArgb(255, 0, 180, 255));
        var midCol = ManualEffectsEngine.ParseHex(settings.AudioMidColorHex, WinColor.FromArgb(255, 168, 85, 247));
        var peakCol = ManualEffectsEngine.ParseHex(settings.AudioPeakColorHex, WinColor.FromArgb(255, 255, 42, 109));

        double energy = Math.Clamp(Math.Max(level, bass * 0.95), 0.0, 1.0);
        double reach = energy * 0.5;
        var frame = new WinColor[count];

        for (int i = 0; i < count; i++)
        {
            double distFromCenter = Math.Abs(zones[i].NormX - 0.5);
            if (distFromCenter <= reach + 0.03)
            {
                double localHit = Math.Clamp(energy * 1.15 - distFromCenter * 0.55 + 0.06 * Math.Sin(phase + i * 0.2), 0.0, 1.0);
                WinColor c = localHit < 0.5
                    ? LerpColor(lowCol, midCol, localHit * 2.0)
                    : LerpColor(midCol, peakCol, (localHit - 0.5) * 2.0);
                double intensity = 0.55 + 0.45 * energy;
                frame[i] = WinColor.FromArgb(
                    255,
                    (byte)Math.Clamp((int)Math.Round(c.R * intensity), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(c.G * intensity), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(c.B * intensity), 0, 255));
            }
            else
            {
                frame[i] = WinColor.FromArgb(
                    255,
                    (byte)(lowCol.R / 14),
                    (byte)(lowCol.G / 14),
                    (byte)(lowCol.B / 14));
            }
        }

        _lampManager.ApplyColors(frame, settings.MasterBrightness);
        return frame;
    }

    private static WinColor LerpColor(WinColor a, WinColor b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return WinColor.FromArgb(
            255,
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
        _cts = null;
    }

    private static string GetDeviceName(IMMDevice dev)
    {
        dev.OpenPropertyStore(0, out var ps);
        try
        {
            var pk = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            ps.GetValue(ref pk, out var pv);
            return pv.vt == 31 ? Marshal.PtrToStringUni(pv.p1) ?? "Unknown" : "Unknown";
        }
        finally
        {
            Marshal.ReleaseComObject(ps);
        }
    }

    private sealed class LoopbackSession : IDisposable
    {
        public string EndpointName { get; }
        private readonly IAudioClient _client;
        private readonly IAudioCaptureClient _capture;
        private readonly int _channels;
        private readonly int _bitsPerSample;
        private readonly double _lpAlpha;
        private bool _started;

        private LoopbackSession(string name, IAudioClient client, IAudioCaptureClient capture, int ch, int sr, int bits)
        {
            EndpointName = name;
            _client = client;
            _capture = capture;
            _channels = ch;
            _bitsPerSample = bits;
            double rc = 1.0 / (2.0 * Math.PI * 180.0);
            double dt = 1.0 / Math.Max(8000, sr);
            _lpAlpha = dt / (rc + dt);
            Marshal.ThrowExceptionForHR(_client.Start());
            _started = true;
        }

        public void Flush()
        {
            try
            {
                while (_capture.GetNextPacketSize(out uint pkt) == 0 && pkt > 0)
                {
                    if (_capture.GetBuffer(out _, out uint frames, out _, out _, out _) != 0) break;
                    _capture.ReleaseBuffer(frames);
                }
            }
            catch { }
        }

        public static LoopbackSession? TryOpen(string filter)
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice? chosen = null;
            string chosenName = "";
            try
            {
                if (string.Equals(filter, "Default", StringComparison.OrdinalIgnoreCase))
                {
                    en.GetDefaultAudioEndpoint(0, 1, out chosen);
                    chosenName = GetDeviceName(chosen);
                }
                else
                {
                    en.EnumAudioEndpoints(0, 1, out var col);
                    col.GetCount(out uint count);
                    Guid iidMeter = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");
                    IMMDevice? bestActive = null;
                    string bestName = "";
                    float bestPeak = -1f;

                    for (uint i = 0; i < count; i++)
                    {
                        col.Item(i, out var d);
                        string name = GetDeviceName(d);
                        if (!string.IsNullOrEmpty(filter) && !string.Equals(filter, "Auto", StringComparison.OrdinalIgnoreCase))
                        {
                            if (name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                            {
                                chosen = d;
                                chosenName = name;
                                break;
                            }
                            Marshal.ReleaseComObject(d);
                        }
                        else
                        {
                            float pk = 0f;
                            if (d.Activate(ref iidMeter, 23, IntPtr.Zero, out var om) == 0 && om != null)
                            {
                                ((IAudioMeterInformation)om).GetPeakValue(out pk);
                                Marshal.ReleaseComObject(om);
                            }
                            if (pk > bestPeak)
                            {
                                if (bestActive != null) Marshal.ReleaseComObject(bestActive);
                                bestPeak = pk;
                                bestActive = d;
                                bestName = name;
                            }
                            else
                            {
                                Marshal.ReleaseComObject(d);
                            }
                        }
                    }

                    if (chosen == null && bestActive != null)
                    {
                        if (bestPeak > 0.0001f)
                        {
                            chosen = bestActive;
                            chosenName = bestName;
                        }
                        else
                        {
                            Marshal.ReleaseComObject(bestActive);
                            en.GetDefaultAudioEndpoint(0, 1, out chosen);
                            chosenName = GetDeviceName(chosen);
                        }
                    }
                    else if (bestActive != null && bestActive != chosen)
                    {
                        Marshal.ReleaseComObject(bestActive);
                    }
                    Marshal.ReleaseComObject(col);
                }

                if (chosen == null) return null;

                Guid iidClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
                Guid iidCap = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
                Marshal.ThrowExceptionForHR(chosen.Activate(ref iidClient, 23, IntPtr.Zero, out var oc));
                var client = (IAudioClient)oc;

                Marshal.ThrowExceptionForHR(client.GetMixFormat(out IntPtr fmt));
                int ch, sr, bits;
                try
                {
                    ch = Marshal.ReadInt16(fmt, 2);
                    sr = Marshal.ReadInt32(fmt, 4);
                    bits = Marshal.ReadInt16(fmt, 14);
                    Guid empty = Guid.Empty;
                    const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
                    Marshal.ThrowExceptionForHR(client.Initialize(0, AUDCLNT_STREAMFLAGS_LOOPBACK, 400000, 0, fmt, ref empty));
                }
                finally
                {
                    Marshal.FreeCoTaskMem(fmt);
                }

                Marshal.ThrowExceptionForHR(client.GetService(ref iidCap, out var ocap));
                return new LoopbackSession(chosenName, client, (IAudioCaptureClient)ocap, ch, sr, bits);
            }
            finally
            {
                if (chosen != null) Marshal.ReleaseComObject(chosen);
                Marshal.ReleaseComObject(en);
            }
        }

        public (double rms, double bassRms) ReadAudioEnergy(ref double lpState)
        {
            double sumSq = 0;
            double bassSq = 0;
            long count = 0;
            while (_capture.GetNextPacketSize(out uint pkt) == 0 && pkt > 0)
            {
                if (_capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _) != 0)
                    break;
                try
                {
                    if ((flags & 2) == 0 && _bitsPerSample == 32 && data != IntPtr.Zero && frames > 0)
                    {
                        int total = (int)frames * _channels;
                        float[] buf = new float[total];
                        Marshal.Copy(data, buf, 0, total);
                        for (int f = 0; f < frames; f++)
                        {
                            double mono = 0;
                            int baseIdx = f * _channels;
                            for (int c = 0; c < _channels; c++) mono += buf[baseIdx + c];
                            mono /= _channels;
                            sumSq += mono * mono;
                            lpState += _lpAlpha * (mono - lpState);
                            bassSq += lpState * lpState;
                        }
                        count += frames;
                    }
                }
                finally
                {
                    _capture.ReleaseBuffer(frames);
                }
            }
            if (count == 0) return (0, 0);
            return (Math.Sqrt(sumSq / count), Math.Sqrt(bassSq / count));
        }

        public void Dispose()
        {
            if (_started)
            {
                try { _client.Stop(); } catch { }
                _started = false;
            }
            try { Marshal.ReleaseComObject(_capture); } catch { }
            try { Marshal.ReleaseComObject(_client); } catch { }
        }
    }

    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), ComImport]
    private class MMDeviceEnumerator { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        int GetCount(out uint pcDevices);
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        int GetState(out int pdwState);
    }

    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] private struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p1, p2; }

    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, ref Guid AudioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        int ReleaseBuffer(uint NumFramesRead);
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        int GetPeakValue(out float pfPeak);
        int GetMeteringChannelCount(out uint pnChannels);
        int GetChannelsPeakValues(uint u32ChannelCount, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] afPeakValues);
    }
}
