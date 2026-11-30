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
        BitDepth = 12,      // 出力のビット深度（8 / 16）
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

    // ---- Phase 3: ISS の検出（GuideCameraApi.h の GC_DETECT_* / GC_DET_* / GC_DETF_*）

    public enum GcDetectMode { Off = 0, Point = 1, Extended = 2 }

    public enum GcDetStatus { None = 0, Ok = 1, Low = 2 }

    [Flags]
    public enum GcDetFlags
    {
        None = 0,
        LowContrast = 0x0001,
        AreaSmall = 0x0002,
        AreaLarge = 0x0004,
        Edge = 0x0008,
        Jump = 0x0010,
        Shape = 0x0020,
        Ambiguous = 0x0040,
        TooMany = 0x0080,
        Reacquire = 0x0100,
        Dim = 0x0200,
        Confirming = 0x0400,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcDetectParams
    {
        public int mode;
        public int minArea;
        public int maxArea;
        public int minContrast;
        public double sigma;
        public double peakFraction;
        public double maxJump;
        public int trackMargin;
        public int lostFrames;
        public int mergeDistance;
        public int edgeMargin;
        public double minConfidence;
        public int minPeak;
        public int confirmFrames;
        private int r0, r1, r2, r3, r4, r5;

        /// <summary>"minArea=3;sigma=6;…" の形にする（mode は含めない）。設定ファイルと試験コンソールで使う。</summary>
        public string ToText()
        {
            var sb = new StringBuilder();
            object boxed = this;
            foreach (var f in typeof(GcDetectParams).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (f.Name == "mode") continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(f.Name).Append('=').Append(Convert.ToString(f.GetValue(boxed), System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>
        /// "name=value" を ';' か ',' で区切った文字列で上書きする。知らない名前や不正な値は例外。
        /// </summary>
        public GcDetectParams With(string text)
        {
            object boxed = this;
            if (!string.IsNullOrWhiteSpace(text))
            {
                foreach (var kv in text.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var a = kv.Split('=');
                    if (a.Length != 2) throw new ArgumentException("検出設定の書き方は name=value です: " + kv);
                    string name = a[0].Trim();
                    var f = typeof(GcDetectParams).GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (f == null || name == "mode") throw new ArgumentException("検出設定に " + name + " はありません");
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    object v = f.FieldType == typeof(int) ? (object)int.Parse(a[1].Trim(), inv) : double.Parse(a[1].Trim(), inv);
                    f.SetValue(boxed, v);
                }
            }
            return (GcDetectParams)boxed;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GcDetection
    {
        public long frameNo;
        public long utcFileTime;
        public double qpcMs;
        public int status;
        public int flags;
        public double x, y;
        public double fullX, fullY;
        public double confidence;
        public int area;
        public int peak;
        public double flux;
        public double background;
        public double noise;
        public double threshold;
        public int bboxX, bboxY, bboxW, bboxH;
        public int searchFull;
        public int candidates;
        public double procMs;
        public int frameWidth, frameHeight;
        public int roiX, roiY, bin;
        /// <summary>16bit の映像を検出用の 8bit にした右シフト量（8bit の映像は 0）。</summary>
        public int detShift;
        private int r1, r2, r3;

        public GcDetStatus Status { get { return (GcDetStatus)status; } }
        public GcDetFlags Flags { get { return (GcDetFlags)flags; } }
        public DateTime Utc { get { return DateTime.FromFileTimeUtc(utcFileTime); } }

        public const string CsvHeader =
            "utc,frame,status,flags,x,y,full_x,full_y,err_x,err_y,confidence,area,peak,flux,background,noise,threshold," +
            "bbox_x,bbox_y,bbox_w,bbox_h,search_full,candidates,proc_ms";

        /// <summary>CSV の 1 行（FR-L1 の検出部分）。誤差は目標（照準点など、全画面座標）があれば「重心 - 目標」。</summary>
        public string ToCsv(double? targetX, double? targetY)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string ex = "", ey = "";
            if (targetX.HasValue && targetY.HasValue && Status != GcDetStatus.None)
            {
                ex = (fullX - targetX.Value).ToString("0.00", ic);
                ey = (fullY - targetY.Value).ToString("0.00", ic);
            }
            return string.Join(",", new[] {
                Utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", ic), frameNo.ToString(ic), Status.ToString(), "0x" + flags.ToString("X4", ic),
                x.ToString("0.00", ic), y.ToString("0.00", ic), fullX.ToString("0.00", ic), fullY.ToString("0.00", ic), ex, ey,
                confidence.ToString("0.000", ic), area.ToString(ic), peak.ToString(ic), flux.ToString("0", ic),
                background.ToString("0.0", ic), noise.ToString("0.00", ic), threshold.ToString("0.0", ic),
                bboxX.ToString(ic), bboxY.ToString(ic), bboxW.ToString(ic), bboxH.ToString(ic),
                searchFull.ToString(ic), candidates.ToString(ic), procMs.ToString("0.000", ic) });
        }

        /// <summary>理由のビットを短い日本語にする（表示とログ用）。</summary>
        public static string FlagText(GcDetFlags f)
        {
            if (f == GcDetFlags.None) return "";
            var parts = new List<string>();
            if ((f & GcDetFlags.LowContrast) != 0) parts.Add("低コントラスト");
            if ((f & GcDetFlags.AreaSmall) != 0) parts.Add("小さい");
            if ((f & GcDetFlags.AreaLarge) != 0) parts.Add("大きすぎ");
            if ((f & GcDetFlags.Edge) != 0) parts.Add("画面端");
            if ((f & GcDetFlags.Jump) != 0) parts.Add("移動量");
            if ((f & GcDetFlags.Shape) != 0) parts.Add("細長い");
            if ((f & GcDetFlags.Ambiguous) != 0) parts.Add("候補複数");
            if ((f & GcDetFlags.TooMany) != 0) parts.Add("画素多すぎ");
            if ((f & GcDetFlags.Reacquire) != 0) parts.Add("再捕捉");
            if ((f & GcDetFlags.Dim) != 0) parts.Add("暗い");
            if ((f & GcDetFlags.Confirming) != 0) parts.Add("確認中");
            return string.Join(",", parts);
        }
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
        // Phase 3
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetDefaultDetectParams(int mode, ref GcDetectParams p);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_SetDetect(int h, ref GcDetectParams p);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_ResetDetect(int h);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_GetDetection(int h, ref GcDetection d, long afterFrameNo, int waitMs);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_DetectImage(ref GcDetectParams p, byte[] image, int width, int height, int stride, ref GcDetection d);
        // Phase 4
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int gc_SimSetObject(int h, double x, double y, double sigma, double amplitude, int visible);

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

        /// <summary>SDK フォルダを追加し、次回の起動のために覚える（video_sources.txt の [sdk]）。</summary>
        public static void AddSdkSearchDir(string dir)
        {
            Check("gc_AddSdkSearchDir", GuideCameraNative.gc_AddSdkSearchDir(dir));
            VideoSourceSettings.AddSdkDir(dir);
        }

        private static bool savedDirsApplied;

        /// <summary>覚えている SDK フォルダを DLL に渡す（最初の列挙・開く・SDK 表示の前に 1 回）。無くなったフォルダは飛ばす。</summary>
        private static void ApplySavedSdkDirs()
        {
            if (savedDirsApplied) return;
            savedDirsApplied = true;
            foreach (var d in VideoSourceSettings.SdkDirs())
            {
                try { if (System.IO.Directory.Exists(d)) GuideCameraNative.gc_AddSdkSearchDir(d); }
                catch (Exception) { }
            }
        }

        public static List<CameraEntry> Enumerate()
        {
            ApplySavedSdkDirs();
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
            ApplySavedSdkDirs();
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
            ApplySavedSdkDirs();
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

        // ---- Phase 3: 検出

        public static GcDetectParams DefaultDetectParams(GcDetectMode mode)
        {
            var p = new GcDetectParams();
            Check("gc_GetDefaultDetectParams", GuideCameraNative.gc_GetDefaultDetectParams((int)mode, ref p));
            return p;
        }

        /// <summary>取得スレッドでの検出を始める・設定を変える（mode = Off で止める）。追跡はやり直しになる。</summary>
        public void SetDetect(GcDetectParams p) { Check("gc_SetDetect", GuideCameraNative.gc_SetDetect(H, ref p)); }

        public void ResetDetect() { Check("gc_ResetDetect", GuideCameraNative.gc_ResetDetect(H)); }

        /// <summary>afterFrameNo より新しい検出結果（最新）を受け取る。戻り値: true = 取得、false = タイムアウト。</summary>
        public bool GetDetection(out GcDetection d, long afterFrameNo, int waitMs)
        {
            d = new GcDetection();
            int r = GuideCameraNative.gc_GetDetection(H, ref d, afterFrameNo, waitMs);
            if (r < 0) throw new GuideCameraException("gc_GetDetection", r);
            return r == 1;
        }

        /// <summary>8bit 1 チャンネルの画像で検出だけ行う（追跡なし）。</summary>
        public static GcDetection DetectImage(GcDetectParams p, byte[] image, int width, int height, int stride)
        {
            var d = new GcDetection();
            Check("gc_DetectImage", GuideCameraNative.gc_DetectImage(ref p, image, width, height, stride, ref d));
            return d;
        }

        /// <summary>
        /// 模擬カメラ（SIM:0 / SIM:1）の点を指定位置（全画面座標）に描かせる。visible: 1 = 描く、0 = 描かない、-1 = 既定の円運動。
        /// 模擬カメラでなければ false。
        /// </summary>
        public bool SimSetObject(double x, double y, double sigma, double amplitude, int visible)
        {
            int r = GuideCameraNative.gc_SimSetObject(H, x, y, sigma, amplitude, visible);
            if (r == -3) return false; // GC_ERR_UNSUPPORTED
            Check("gc_SimSetObject", r);
            return true;
        }

        public bool IsSimulator { get { return Id != null && Id.StartsWith("SIM:", StringComparison.OrdinalIgnoreCase); } }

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
