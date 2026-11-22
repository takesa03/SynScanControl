using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SynScanControl
{
    // SVBONY_DLL/GuideCameraApi.h の C API の P/Invoke 定義と、扱いやすくしたラッパー。
    // 構造体を変えたら GuideCameraApi.h と揃えること。
    // このファイルは tools/GuideCamTest（.NET 8）からもリンクして使うので、C# 7.3 の範囲で書く。

    public enum GcControl
    {
        ExposureUs = 0,
        Gain = 1,
        Offset = 2,
        UsbTraffic = 3,
        Speed = 4,
        WbR = 5,
        WbG = 6,
        WbB = 7,
        Gamma = 8,
        Flip = 9,
        PlaySpeed = 10,     // SER 再生: 再生速度（1 = 記録時の速さ）
        PlayPosition = 11,  // SER 再生: 次に出すフレームの番号
    }

    public enum GcBayer
    {
        None = 0, RGGB = 1, BGGR = 2, GRBG = 3, GBRG = 4,
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct GcProviderInfo
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] vendor;
        public int loaded;
        public int cameraCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] sdkVersion;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 260)] public byte[] dllPath;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 192)] public byte[] error;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct GcCameraInfoRaw
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)] public byte[] id;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] vendor;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] model;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] serial;
        public int openedHere;
        public int reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcCameraCaps
    {
        public int maxWidth;
        public int maxHeight;
        public int isColor;
        public int bayer;
        public int maxBin;
        public int bitDepth;
        public int widthAlign;
        public int heightAlign;
        public double pixelSizeUm;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] model;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcControlCaps
    {
        public int supported;
        public int writable;
        public double minValue;
        public double maxValue;
        public double step;
        public double value;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcFrameInfo
    {
        public int width;
        public int height;
        public int bpp;
        public int channels;
        public int bayer;
        public int bytes;
        public long frameNo;
        public long utcFileTime;
        public double qpcMs;
        public double sdkMs;

        public DateTime Utc { get { return DateTime.FromFileTimeUtc(utcFileTime); } }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcStats
    {
        public long framesCaptured;
        public long framesRead;
        public long framesSkipped;
        public long sdkDropped;
        public long errors;
        public double fps;
        public double fpsLimit;
        public double avgSdkMs;
        public double lastFrameAgeMs;
        public int streaming;
        public int recording;
        public long framesRecorded;
        public long recordDropped;
        public int sourceWidth;
        public int sourceHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcWindowInfoRaw
    {
        public long hwnd;
        public int width;
        public int height;
        public int pid;
        public int reserved;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] title;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] process;
    }

    public static class GuideCameraNative
    {
        private const string Dll = "SVBONYDLL.dll";

        public const int OK = 0;
        public const int ERR_BUFFER = -6;

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetApiVersion();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] public static extern int gc_AddSdkSearchDir(string dir);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetProviders([Out] GcProviderInfo[] list, int maxCount);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_EnumerateCameras([Out] GcCameraInfoRaw[] list, int maxCount);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_Open(byte[] idUtf8);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_Close(int h);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_Shutdown();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetCaps(int h, ref GcCameraCaps caps);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetControlCaps(int h, int control, ref GcControlCaps caps);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_SetControl(int h, int control, double value);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetControl(int h, int control, out double value);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_SetRoi(int h, int x, int y, int width, int height, int bin);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetRoi(int h, out int x, out int y, out int width, out int height, out int bin);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_SetFpsLimit(int h, double fps);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_Start(int h);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_Stop(int h);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetFrame(int h, byte[] buffer, int bufferSize, ref GcFrameInfo info, long afterFrameNo, int waitMs);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetStats(int h, ref GcStats stats);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetLastError(byte[] buffer, int bufferSize);
        // Phase 2
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_EnumerateWindows([Out] GcWindowInfoRaw[] list, int maxCount);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] public static extern int gc_StartRecord(int h, string path);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_StopRecord(int h);

        internal static string Str(byte[] b)
        {
            if (b == null) return "";
            int n = Array.IndexOf(b, (byte)0);
            return Encoding.UTF8.GetString(b, 0, n < 0 ? b.Length : n);
        }

        public static string LastError()
        {
            var buf = new byte[512];
            gc_GetLastError(buf, buf.Length);
            return Str(buf);
        }
    }

    public class GuideCameraException : Exception
    {
        public int Code { get; private set; }
        public GuideCameraException(string op, int code)
            : base(string.Format("{0} 失敗（{1}）: {2}", op, code, GuideCameraNative.LastError()))
        {
            Code = code;
        }
    }

    public class CameraEntry
    {
        public string Id;
        public string Vendor;
        public string Model;
        public string Serial;
        public bool OpenedHere;
        public override string ToString()
        {
            return string.Format("{0} {1}{2}{3}", Vendor, Model,
                string.IsNullOrEmpty(Serial) ? "" : " #" + Serial, OpenedHere ? "（使用中）" : "");
        }
    }

    /// <summary>取り込み候補のウィンドウ。</summary>
    public class WindowEntry
    {
        public IntPtr Hwnd;
        public int Width;
        public int Height;
        public int Pid;
        public string Title;
        public string Process;
        /// <summary>gc_Open に渡す ID（HWND 指定。ウィンドウを開き直すと変わる）。</summary>
        public string Id { get { return "WIN:0x" + Hwnd.ToInt64().ToString("X"); } }
        public override string ToString()
        {
            return string.Format("{0}  [{1}  {2}x{3}]", Title, Process, Width, Height);
        }
    }

    public class ProviderEntry
    {
        public string Vendor;
        public bool Loaded;
        public int CameraCount;
        public string SdkVersion;
        public string DllPath;
        public string Error;
        public override string ToString()
        {
            return Loaded
                ? string.Format("{0}: SDK {1} {2} 台（{3}）", Vendor, SdkVersion, CameraCount, DllPath)
                : string.Format("{0}: 未読み込み（{1}）", Vendor, Error);
        }
    }

    /// <summary>開いたガイドカメラ 1 台。Dispose で閉じる。</summary>
    public sealed class GuideCamera : IDisposable
    {
        private int handle;
        public string Id { get; private set; }
        public GcCameraCaps Caps { get; private set; }

        public static int ApiVersion { get { return GuideCameraNative.gc_GetApiVersion(); } }

        public static void AddSdkSearchDir(string dir)
        {
            Check("gc_AddSdkSearchDir", GuideCameraNative.gc_AddSdkSearchDir(dir));
        }

        public static List<CameraEntry> Enumerate()
        {
            var list = new List<CameraEntry>();
            int n = GuideCameraNative.gc_EnumerateCameras(null, 0);
            if (n <= 0) return list;
            var raw = new GcCameraInfoRaw[n];
            n = Math.Min(n, GuideCameraNative.gc_EnumerateCameras(raw, raw.Length));
            for (int i = 0; i < n; i++)
            {
                list.Add(new CameraEntry
                {
                    Id = GuideCameraNative.Str(raw[i].id),
                    Vendor = GuideCameraNative.Str(raw[i].vendor),
                    Model = GuideCameraNative.Str(raw[i].model),
                    Serial = GuideCameraNative.Str(raw[i].serial),
                    OpenedHere = raw[i].openedHere != 0,
                });
            }
            return list;
        }

        public static List<ProviderEntry> Providers()
        {
            var list = new List<ProviderEntry>();
            int n = GuideCameraNative.gc_GetProviders(null, 0);
            if (n <= 0) return list;
            var raw = new GcProviderInfo[n];
            GuideCameraNative.gc_GetProviders(raw, n);
            foreach (var p in raw)
            {
                list.Add(new ProviderEntry
                {
                    Vendor = GuideCameraNative.Str(p.vendor),
                    Loaded = p.loaded != 0,
                    CameraCount = p.cameraCount,
                    SdkVersion = GuideCameraNative.Str(p.sdkVersion),
                    DllPath = GuideCameraNative.Str(p.dllPath),
                    Error = GuideCameraNative.Str(p.error),
                });
            }
            return list;
        }

        public static void Shutdown() { GuideCameraNative.gc_Shutdown(); }

        /// <summary>取り込める（表示中でタイトルのある）ウィンドウの一覧。本アプリのウィンドウは含まない。</summary>
        public static List<WindowEntry> EnumerateWindows()
        {
            var list = new List<WindowEntry>();
            int n = GuideCameraNative.gc_EnumerateWindows(null, 0);
            if (n <= 0) return list;
            var raw = new GcWindowInfoRaw[n + 8];
            n = Math.Min(raw.Length, GuideCameraNative.gc_EnumerateWindows(raw, raw.Length));
            for (int i = 0; i < n; i++)
            {
                list.Add(new WindowEntry
                {
                    Hwnd = new IntPtr(raw[i].hwnd),
                    Width = raw[i].width,
                    Height = raw[i].height,
                    Pid = raw[i].pid,
                    Title = GuideCameraNative.Str(raw[i].title),
                    Process = GuideCameraNative.Str(raw[i].process),
                });
            }
            return list;
        }

        /// <summary>タイトルの一部でウィンドウを指定する ID（"WIN:title=..."）。設定の保存に向く。</summary>
        public static string WindowIdByTitle(string titlePart) { return "WIN:title=" + titlePart; }

        /// <summary>SER ファイル再生の ID。</summary>
        public static string SerFileId(string path) { return "SER:" + path; }

        public bool IsWindowSource { get { return Id.StartsWith("WIN:", StringComparison.Ordinal); } }
        public bool IsSerFile { get { return Id.StartsWith("SER:", StringComparison.Ordinal); } }

        /// <summary>取得したフレームを SER に録画する（書き込みは別スレッド）。</summary>
        public void StartRecord(string path) { Check("gc_StartRecord", GuideCameraNative.gc_StartRecord(H, path)); }
        public void StopRecord() { Check("gc_StopRecord", GuideCameraNative.gc_StopRecord(H)); }

        public GuideCamera(string id)
        {
            var bytes = Encoding.UTF8.GetBytes(id + "\0");
            int h = GuideCameraNative.gc_Open(bytes);
            if (h <= 0) throw new GuideCameraException("gc_Open " + id, h);
            handle = h;
            Id = id;
            var caps = new GcCameraCaps();
            Check("gc_GetCaps", GuideCameraNative.gc_GetCaps(handle, ref caps));
            Caps = caps;
        }

        public string Model { get { return GuideCameraNative.Str(Caps.model); } }

        /// <summary>Caps を読み直す（ウィンドウ取り込みでは、ウィンドウの大きさが変わると maxWidth/maxHeight が変わる）。</summary>
        public GcCameraCaps RefreshCaps()
        {
            var caps = new GcCameraCaps();
            Check("gc_GetCaps", GuideCameraNative.gc_GetCaps(H, ref caps));
            Caps = caps;
            return caps;
        }

        public bool TryGetControlCaps(GcControl c, out GcControlCaps caps)
        {
            caps = new GcControlCaps();
            return GuideCameraNative.gc_GetControlCaps(H, (int)c, ref caps) == GuideCameraNative.OK && caps.supported != 0;
        }

        public void SetControl(GcControl c, double value)
        {
            Check("gc_SetControl " + c, GuideCameraNative.gc_SetControl(H, (int)c, value));
        }

        public double GetControl(GcControl c)
        {
            double v;
            Check("gc_GetControl " + c, GuideCameraNative.gc_GetControl(H, (int)c, out v));
            return v;
        }

        public void SetRoi(int x, int y, int width, int height, int bin)
        {
            Check("gc_SetRoi", GuideCameraNative.gc_SetRoi(H, x, y, width, height, bin));
        }

        public void GetRoi(out int x, out int y, out int width, out int height, out int bin)
        {
            Check("gc_GetRoi", GuideCameraNative.gc_GetRoi(H, out x, out y, out width, out height, out bin));
        }

        public void SetFpsLimit(double fps) { Check("gc_SetFpsLimit", GuideCameraNative.gc_SetFpsLimit(H, fps)); }
        public void Start() { Check("gc_Start", GuideCameraNative.gc_Start(H)); }
        public void Stop() { Check("gc_Stop", GuideCameraNative.gc_Stop(H)); }

        /// <summary>
        /// afterFrameNo より新しいフレームを buffer に受け取る。buffer が小さければ作り直す。
        /// 戻り値: true = 取得、false = タイムアウト。
        /// </summary>
        public bool GetFrame(ref byte[] buffer, out GcFrameInfo info, long afterFrameNo, int waitMs)
        {
            info = new GcFrameInfo();
            if (buffer == null) buffer = new byte[Caps.maxWidth * Caps.maxHeight];
            int r = GuideCameraNative.gc_GetFrame(H, buffer, buffer.Length, ref info, afterFrameNo, waitMs);
            if (r == GuideCameraNative.ERR_BUFFER)
            {
                buffer = new byte[info.bytes];
                r = GuideCameraNative.gc_GetFrame(H, buffer, buffer.Length, ref info, afterFrameNo, 0);
            }
            if (r < 0) throw new GuideCameraException("gc_GetFrame", r);
            return r == 1;
        }

        public GcStats GetStats()
        {
            var s = new GcStats();
            Check("gc_GetStats", GuideCameraNative.gc_GetStats(H, ref s));
            return s;
        }

        private int H
        {
            get
            {
                if (handle <= 0) throw new ObjectDisposedException("GuideCamera");
                return handle;
            }
        }

        private static void Check(string op, int r)
        {
            if (r < 0) throw new GuideCameraException(op, r);
        }

        public void Dispose()
        {
            if (handle > 0)
            {
                GuideCameraNative.gc_Close(handle);
                handle = 0;
            }
        }
    }
}
