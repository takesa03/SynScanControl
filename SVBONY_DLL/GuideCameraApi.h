// GuideCameraApi.h
// マルチメーカー対応ガイドカメラの公開 C API（Phase 1、Phase 2 でウィンドウ取り込みと SER を追加）。
// C# からは SynScanControl/GuideCameraDll.cs で P/Invoke する。構造体を変えたら両方を揃えること。
//
// ・カメラは「ID 文字列」で指定して開く（例 "QHY:QHY5III462C-xxxx"、"SVB:<シリアル>"、"SIM:0"）。
//   最初に見つかったカメラを開く動作はしない（FR-C4）。
// ・カメラ以外の映像源も同じ API で扱う（Phase 2）。
//     "WIN:0x<HWND 16 進>" / "WIN:title=<タイトルの一部>"  … Windows Graphics Capture でウィンドウを取り込む
//     "SER:<ファイルのパス（UTF-8）>"                        … SER ファイルを再生する
//   これらは gc_EnumerateCameras には出ない。ウィンドウは gc_EnumerateWindows で探す。
// ・各社 SDK の DLL は実行時に LoadLibrary で読み込む。DLL が無いメーカーは一覧に出ないだけで、
//   他のメーカーのカメラは使える（FR-C8）。
// ・取得はカメラごとの専用スレッドで行い、最新フレームだけを保持する（古いフレームは捨てる）。
// ・すべての関数はスレッドセーフ。SDK の呼び出しは取得中は取得スレッドに集約される。
#pragma once

#ifdef SVBONYDLL_EXPORTS
#define GC_API extern "C" __declspec(dllexport)
#else
#define GC_API extern "C" __declspec(dllimport)
#endif

#define GC_API_VERSION 2

// 戻り値（負の値はエラー）
#define GC_OK                0
#define GC_ERR_GENERAL      -1
#define GC_ERR_HANDLE       -2   // 無効なハンドル
#define GC_ERR_UNSUPPORTED  -3   // このカメラでは使えない機能
#define GC_ERR_NO_SDK       -4   // SDK の DLL が読み込まれていない
#define GC_ERR_NOT_FOUND    -5   // ID のカメラが見つからない
#define GC_ERR_BUFFER       -6   // バッファが小さい
#define GC_ERR_IN_USE       -7   // 既に開いている、または他のアプリが使用中
#define GC_ERR_ARG          -8   // 引数が不正
#define GC_ERR_BUSY         -9   // 取得スレッドが応答しない
#define GC_ERR_SDK         -10   // SDK がエラーを返した（詳細は gc_GetLastError）

// ベイヤー配列（メーカー共通の番号に変換して返す）
#define GC_BAYER_NONE 0
#define GC_BAYER_RGGB 1
#define GC_BAYER_BGGR 2
#define GC_BAYER_GRBG 3
#define GC_BAYER_GBRG 4

// 制御項目
enum GcControl {
	GC_CTL_EXPOSURE_US = 0, // 露出（マイクロ秒）
	GC_CTL_GAIN = 1,
	GC_CTL_OFFSET = 2,      // オフセット / ブラックレベル
	GC_CTL_USB_TRAFFIC = 3, // QHY: USB トラフィック（大きいほど帯域を抑える）
	GC_CTL_SPEED = 4,       // QHY: 転送速度 / SVBONY: フレーム速度モード（0 低 1 中 2 高）
	GC_CTL_WB_R = 5,
	GC_CTL_WB_G = 6,
	GC_CTL_WB_B = 7,
	GC_CTL_GAMMA = 8,
	GC_CTL_FLIP = 9,        // SVBONY: 0 なし 1 左右 2 上下 3 両方
	GC_CTL_PLAY_SPEED = 10, // SER 再生: 再生速度（1 = 記録時の速さ）
	GC_CTL_PLAY_POSITION = 11, // SER 再生: 次に出すフレームの番号（0 から）
	GC_CTL_COUNT = 12
};

#pragma pack(push, 8)

typedef struct GcProviderInfo {
	char vendor[16];       // "QHY" "SVB" "SIM"
	int loaded;            // 1: SDK 読み込み済み
	int cameraCount;       // 直近の列挙で見つかった台数
	char sdkVersion[64];
	char dllPath[260];
	char error[192];       // 読み込めなかった理由
} GcProviderInfo;

typedef struct GcCameraInfo {
	char id[128];          // gc_Open に渡す ID
	char vendor[16];
	char model[64];
	char serial[64];
	int openedHere;        // 1: このアプリで開いている
	int reserved;
} GcCameraInfo;

typedef struct GcCameraCaps {
	int maxWidth;
	int maxHeight;
	int isColor;
	int bayer;             // GC_BAYER_*
	int maxBin;
	int bitDepth;          // 出力のビット深度（現状 8 固定）
	int widthAlign;        // ROI 幅の倍数
	int heightAlign;       // ROI 高さの倍数
	double pixelSizeUm;
	char model[64];
} GcCameraCaps;

typedef struct GcControlCaps {
	int supported;
	int writable;
	double minValue;
	double maxValue;
	double step;
	double value;          // 現在値
} GcControlCaps;

typedef struct GcFrameInfo {
	int width;
	int height;
	int bpp;               // 1 画素のビット数（8）
	int channels;          // 1（RAW / モノクロ）
	int bayer;             // GC_BAYER_*（ROI の開始位置を含めた配列）
	int bytes;             // 画像のバイト数 = width * height * channels * bpp/8
	long long frameNo;     // 1 から始まる通し番号
	long long utcFileTime; // 取得完了時刻（FILETIME、UTC、100 ns 単位）
	double qpcMs;          // 取得完了時刻（QueryPerformanceCounter をミリ秒に換算。Stopwatch と同じ時間軸）
	double sdkMs;          // SDK のフレーム取得呼び出しにかかった時間
} GcFrameInfo;

typedef struct GcStats {
	long long framesCaptured;  // SDK から取得したフレーム数
	long long framesRead;      // gc_GetFrame で読み出されたフレーム数
	long long framesSkipped;   // 読み出される前に新しいフレームで上書きされた数（正常動作）
	long long sdkDropped;      // SDK が報告する取りこぼし数（不明なら -1）
	long long errors;          // 取得エラーの回数
	double fps;                // 直近 1 秒の取得 fps
	double fpsLimit;           // 0 = 制限なし
	double avgSdkMs;           // SDK 取得呼び出しの平均時間（直近 1 秒）
	double lastFrameAgeMs;     // 最新フレームからの経過時間
	int streaming;
	int recording;             // 1: gc_StartRecord で録画中
	long long framesRecorded;  // 録画したフレーム数
	long long recordDropped;   // 書き込みが追いつかず録画できなかったフレーム数
	int sourceWidth;           // 取り込み元の現在の大きさ（ウィンドウ取り込みのみ。不明なら 0）
	int sourceHeight;
} GcStats;

typedef struct GcWindowInfo {
	long long hwnd;
	int width;             // 取り込まれる大きさ（枠を含むウィンドウの大きさ）
	int height;
	int pid;
	int reserved;
	char title[256];       // UTF-8
	char process[64];      // 実行ファイル名
} GcWindowInfo;

#pragma pack(pop)

GC_API int gc_GetApiVersion(void);

// SDK の DLL を探すフォルダを追加する（既定は本 DLL のフォルダ）。列挙の前に呼ぶ。
GC_API int gc_AddSdkSearchDir(const wchar_t* dir);

// 各メーカー SDK の読み込み状態。戻り値はメーカー数。
GC_API int gc_GetProviders(GcProviderInfo* list, int maxCount);

// 接続中のカメラを列挙する。戻り値は見つかった台数（maxCount を超えることがある）。
// このアプリで開いているカメラがあるメーカーは、再走査せず前回の結果を返す。
GC_API int gc_EnumerateCameras(GcCameraInfo* list, int maxCount);

// ID でカメラを開く。戻り値は正のハンドル、または負のエラー。
GC_API int gc_Open(const char* id);
GC_API int gc_Close(int handle);
// 全カメラを閉じ、SDK の資源を解放する（アプリ終了時）。
GC_API int gc_Shutdown(void);

GC_API int gc_GetCaps(int handle, GcCameraCaps* caps);
GC_API int gc_GetControlCaps(int handle, int control, GcControlCaps* caps);
GC_API int gc_SetControl(int handle, int control, double value);
GC_API int gc_GetControl(int handle, int control, double* value);

// ROI はビニング後の座標・サイズで指定する。幅・高さは caps の倍数に切り下げ、開始位置は偶数にする。
// 取得中でも呼べる（内部で取得を一時停止して再開する）。
GC_API int gc_SetRoi(int handle, int x, int y, int width, int height, int bin);
GC_API int gc_GetRoi(int handle, int* x, int* y, int* width, int* height, int* bin);

// 取得 fps の上限（ソフトウェア）。0 で無制限。USB 帯域を抑えたいときは露出や USB_TRAFFIC も使う。
GC_API int gc_SetFpsLimit(int handle, double fps);

GC_API int gc_Start(int handle);
GC_API int gc_Stop(int handle);

// afterFrameNo より新しいフレームを buffer にコピーする。waitMs まで待つ。
// 戻り値: 1 = 取得、0 = タイムアウト、負 = エラー（GC_ERR_BUFFER のとき info->bytes に必要サイズ）。
GC_API int gc_GetFrame(int handle, unsigned char* buffer, int bufferSize, GcFrameInfo* info,
	long long afterFrameNo, int waitMs);

GC_API int gc_GetStats(int handle, GcStats* stats);

// ---- Phase 2

// 取り込める（表示中で、タイトルのある）トップレベルウィンドウの一覧。本アプリ自身のウィンドウは除く。
// 戻り値は見つかった数（maxCount を超えることがある）。
GC_API int gc_EnumerateWindows(GcWindowInfo* list, int maxCount);

// 取得したフレームを SER ファイルに書き出す（書き込みは別スレッド）。取得中でなくても開始できる。
// ROI を変えてフレームの大きさが変わると、それ以降のフレームは録画しない（recordDropped に数える）。
GC_API int gc_StartRecord(int handle, const wchar_t* path);
GC_API int gc_StopRecord(int handle);

// 呼び出したスレッドで直近に起きたエラーの説明（UTF-8）。戻り値は文字数。
GC_API int gc_GetLastError(char* buffer, int bufferSize);
