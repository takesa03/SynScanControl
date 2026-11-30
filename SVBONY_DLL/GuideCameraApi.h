// GuideCameraApi.h
// マルチメーカー対応ガイドカメラの公開 C API（Phase 1、Phase 2 でウィンドウ取り込みと SER、Phase 3 で ISS の検出を追加）。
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

#define GC_API_VERSION 4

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
	GC_CTL_BIT_DEPTH = 12,  // 出力のビット深度（8 / 16）。取得中に変えると停止・再開を挟む
	GC_CTL_COUNT = 13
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
	int bitDepth;          // 出力できる最大のビット深度（8 または 16）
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
	int bpp;               // 1 画素のビット数（8 または 16。16 はリトルエンディアン）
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

// ---- Phase 3: ISS の検出

// 検出方式
#define GC_DETECT_OFF      0
#define GC_DETECT_POINT    1   // ガイド用: 点状で飽和した像（FR-V3）
#define GC_DETECT_EXTENDED 2   // メイン用: 広がった像、向きが変わる。近い領域をまとめる（FR-V4）

// 検出の状態
#define GC_DET_NONE 0          // 見つからない（候補が条件を満たさない）
#define GC_DET_OK   1          // 検出。信頼度が minConfidence 以上
#define GC_DET_LOW  2          // 候補はあるが信頼度が低い（補正に使わないこと）

// 信頼度を下げた、または候補を捨てた理由（GcDetection.flags のビット）
#define GC_DETF_LOW_CONTRAST 0x0001  // 背景との差が小さい
#define GC_DETF_AREA_SMALL   0x0002
#define GC_DETF_AREA_LARGE   0x0004  // 月、建物の灯り、ドームの縁など
#define GC_DETF_EDGE         0x0008  // 画面端に接している（見切れ）
#define GC_DETF_JUMP         0x0010  // 予測位置から maxJump 以上離れている
#define GC_DETF_SHAPE        0x0020  // 細長い（照準線、枠線、文字など）
#define GC_DETF_AMBIGUOUS    0x0040  // 同程度の明るさの候補が他にもある（星など）
#define GC_DETF_TOO_MANY     0x0080  // 閾値を超える画素が多すぎる（雲、薄明など）
#define GC_DETF_REACQUIRE    0x0100  // 追跡していない（全画面から探し直している、または確認中）
#define GC_DETF_DIM          0x0200  // 最大輝度が minPeak 未満（星など）
#define GC_DETF_CONFIRMING   0x0400  // 見失った後の確認中（confirmFrames に達するまで LOW）

#pragma pack(push, 8)

typedef struct GcDetectParams {
	int mode;              // GC_DETECT_*
	int minArea;           // 領域の最小画素数（ビニング後）
	int maxArea;           // 最大画素数。0 = 制限なし
	int minContrast;       // 閾値の下限（背景からの輝度差、0〜255）
	double sigma;          // 閾値 = 背景 + sigma × ノイズ（他の 2 条件と大きいほう）
	double peakFraction;   // 閾値 = 背景 + peakFraction × (最大輝度 - 背景)
	double maxJump;        // 予測位置からの移動量の上限（画素）。0 = 制限なし
	int trackMargin;       // 追跡窓の余白（画素）。0 = 追跡せず毎回全画面
	int lostFrames;        // これだけ続けて見失ったら全画面探索に戻る
	int mergeDistance;     // この距離（画素）以内の領域を 1 つの像にまとめる（パネルの分離、照準線による分断）
	int edgeMargin;        // 画面端からこの距離以内に接していたら見切れとみなす
	double minConfidence;  // GC_DET_OK とする信頼度の下限（0〜1）
	int minPeak;           // 像の最大輝度の下限（0〜255）。POINT では飽和に近い値にして星を除く
	int confirmFrames;     // 見失った後、同じ場所にこれだけ続けて見えるまで OK にしない（誤検出で補正が動かないように）
	int reserved[6];
} GcDetectParams;

typedef struct GcDetection {
	long long frameNo;     // 対応するフレーム（gc_GetFrame の frameNo と同じ）
	long long utcFileTime;
	double qpcMs;          // フレームの取得時刻
	int status;            // GC_DET_*
	int flags;             // GC_DETF_*
	// 以下は選んだ候補の値。status が NONE でも、捨てた候補があれば最も明るいものの値が入る（原因の確認用）
	double x, y;           // 重心（フレームの画素座標。画素 i の中心が i + 0.5）
	double fullX, fullY;   // 重心（ビニング前の全画面座標。照準点と同じ座標系）
	double confidence;     // 0〜1
	int area;              // 画素数
	int peak;              // 最大輝度
	double flux;           // Σ(輝度 - 背景)
	double background;
	double noise;
	double threshold;
	int bboxX, bboxY, bboxW, bboxH;  // 外接矩形（フレームの画素座標）
	int searchFull;        // 1: 全画面を探した、0: 追跡窓だけ探した
	int candidates;        // 閾値を超えた領域の数
	double procMs;         // 検出にかかった時間（NFR-5）
	int frameWidth, frameHeight;
	int roiX, roiY, bin;   // このフレームの ROI（ビニング後の座標）
	int detShift;          // 16bit の映像を検出用の 8bit にした右シフト量（8bit の映像は 0）
	int reserved[3];
} GcDetection;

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

// ---- Phase 3

// 方式ごとの既定値を params に入れる。
GC_API int gc_GetDefaultDetectParams(int mode, GcDetectParams* params);

// 取得したフレームごとに、取得スレッドで検出する（mode = GC_DETECT_OFF か NULL で止める）。
// 検出結果はフレームと同時に公開されるので、gc_GetFrame で得たフレームの結果は必ず取れる。
// 設定を変えたとき、ROI やフレームの大きさが変わったときは追跡をやり直す。
GC_API int gc_SetDetect(int handle, const GcDetectParams* params);
// 追跡を捨てて、次のフレームは全画面から探す。
GC_API int gc_ResetDetect(int handle);
// afterFrameNo より新しい検出結果（最新のもの）を out に入れる。waitMs まで待つ。
// 戻り値: 1 = 取得、0 = タイムアウト（検出が止まっているときも 0）、負 = エラー。
GC_API int gc_GetDetection(int handle, GcDetection* out, long long afterFrameNo, int waitMs);

// 外部から渡した 8bit 1 チャンネルの画像で検出だけ行う（追跡なし、毎回全画面）。試験や他の入力用。
// stride は 1 行のバイト数。out の roiX/roiY/bin は 0/0/1、fullX/fullY は x/y と同じ。
GC_API int gc_DetectImage(const GcDetectParams* params, const unsigned char* image, int width, int height,
	int stride, GcDetection* out);

// ---- Phase 4（閉ループ試験用）

// 模擬カメラ（SIM:0 / SIM:1）の明るい点を、外部（模擬架台）から指定した位置に描かせる。
// x, y はセンサー全画面の画素座標（画素 i の中心が i + 0.5）。sigma は広がり（画素）、amplitude は明るさ（背景からの増分）。
// visible: 1 = 指定位置に描く、0 = 描かない（見失いの試験）、-1 = 既定の動き（円運動）に戻す。
// 模擬カメラ以外では GC_ERR_UNSUPPORTED。
GC_API int gc_SimSetObject(int handle, double x, double y, double sigma, double amplitude, int visible);

// 呼び出したスレッドで直近に起きたエラーの説明（UTF-8）。戻り値は文字数。
GC_API int gc_GetLastError(char* buffer, int bufferSize);
