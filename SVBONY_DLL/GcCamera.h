// GcCamera.h
// カメラ抽象化の内部インターフェース。メーカーごとの差異は ICamera の実装クラスに閉じ込める。
// SDK 呼び出しのスレッド管理は GcEngine.cpp（CameraSession）が行うので、実装クラスはスレッドセーフでなくてよい。
#pragma once

#include "GuideCameraApi.h"
#include <windows.h>
#include <cstdint>
#include <memory>
#include <string>
#include <vector>
#include <atomic>

namespace gc {

struct Roi {
	int x = 0, y = 0, width = 0, height = 0, bin = 1;
};

struct DeviceEntry {
	std::string id;      // "QHY:..." など。gc_Open に渡す
	std::string model;
	std::string serial;
	std::string native;  // メーカー SDK 内の識別子（QHY の ID 文字列、SVB のシリアルなど）
};

class ICamera {
public:
	virtual ~ICamera() {}

	// 開いた状態で生成される。Close はデストラクタでも呼ばれる。
	virtual void Close() = 0;

	virtual void GetCaps(GcCameraCaps& caps) = 0;
	virtual int GetControlCaps(int control, GcControlCaps& caps) = 0;
	virtual int SetControl(int control, double value) = 0;
	virtual int GetControl(int control, double& value) = 0;

	// 停止中に呼ばれる（取得中の変更は CameraSession が停止・再開を挟む）。
	// roi は実際に設定した値に書き換える。
	virtual int SetRoi(Roi& roi) = 0;
	virtual Roi GetRoi() = 0;

	virtual int StartStream() = 0;
	virtual int StopStream() = 0;

	// GetFrame に渡すバッファの必要サイズ（SDK によっては画像より大きい）。
	virtual size_t FrameBufferSize() = 0;

	// 1 = 取得（info の width/height/bpp/channels/bayer/bytes を設定）、0 = タイムアウト、負 = エラー。
	virtual int GetFrame(uint8_t* buffer, size_t size, GcFrameInfo& info, int timeoutMs) = 0;

	virtual long long SdkDroppedFrames() { return -1; }

	// 取り込み元の現在の大きさ（ウィンドウ取り込みで、ウィンドウの大きさが変わったことを知らせる）。
	virtual bool GetSourceSize(int& width, int& height) { (void)width; (void)height; return false; }

	// 模擬カメラだけが対応する（gc_SimSetObject）。取得スレッドと並行して呼ばれる。
	virtual int SetSimObject(double x, double y, double sigma, double amplitude, int visible) {
		(void)x; (void)y; (void)sigma; (void)amplitude; (void)visible; return GC_ERR_UNSUPPORTED;
	}

	const std::string& LastError() const { return lastError_; }

protected:
	void SetError(const std::string& s) { lastError_ = s; }
	std::string lastError_;
};

class ICameraProvider {
public:
	virtual ~ICameraProvider() {}
	virtual const char* Vendor() const = 0;

	// SDK の DLL を読み込む。既に読み込み済みなら何もしない。
	virtual bool Load(const std::vector<std::wstring>& searchDirs) = 0;
	virtual bool Loaded() const = 0;
	virtual void Unload() = 0;

	virtual int Enumerate(std::vector<DeviceEntry>& out) = 0;
	// 列挙に出ない ID（ウィンドウ、ファイル）を解決する。対応しないなら false。
	virtual bool ResolveId(const std::string& id, DeviceEntry& dev, std::string& error) {
		(void)id; (void)dev; (void)error; return false;
	}
	// 同じ ID を複数開けるか（同じウィンドウの別領域、同じファイルの再生など）。
	virtual bool AllowMultipleOpen() const { return false; }
	// 失敗時は nullptr を返し、error に理由を入れる。
	virtual std::unique_ptr<ICamera> Open(const DeviceEntry& dev, std::string& error) = 0;

	std::string sdkVersion;
	std::string dllPath;
	std::string loadError;
};

std::unique_ptr<ICameraProvider> CreateQhyProvider();
std::unique_ptr<ICameraProvider> CreateSvbProvider();
std::unique_ptr<ICameraProvider> CreateSimProvider();
std::unique_ptr<ICameraProvider> CreateWindowProvider();  // GcWindow.cpp
std::unique_ptr<ICameraProvider> CreateSerProvider();     // GcSer.cpp

// トップレベルウィンドウの一覧（GcWindow.cpp）
int EnumerateWindows(GcWindowInfo* list, int maxCount);

// SER ファイルの書き出し（GcSer.cpp）。呼び出しは 1 スレッドから。
class SerWriter {
public:
	~SerWriter() { Close(); }
	// bayer は GC_BAYER_*。モノクロ / RAW の 8bit または 16bit（リトルエンディアン）。
	bool Open(const std::wstring& path, int width, int height, int bayer, int bpp, std::string& error);
	bool WriteFrame(const uint8_t* data, size_t bytes, long long utcFileTime, std::string& error);
	void Close();
	bool IsOpen() const { return file_ != INVALID_HANDLE_VALUE; }
	long long Frames() const { return (long long)times_.size(); }
private:
	HANDLE file_ = INVALID_HANDLE_VALUE;
	int width_ = 0, height_ = 0, bytesPerPixel_ = 1;
	std::vector<long long> times_;
};

std::wstring Widen(const std::string& utf8);

// ISS の検出（GcDetect.cpp）。追跡の状態を持つ。呼び出しは 1 スレッドから。
void DefaultDetectParams(int mode, GcDetectParams& p);

class Detector {
public:
	Detector();
	// 設定を変えると追跡をやり直す。
	void SetParams(const GcDetectParams& p);
	const GcDetectParams& Params() const { return p_; }
	void Reset();
	// 8bit 1 チャンネルの画像で検出する。out のフレーム情報（frameNo、時刻、ROI、full 座標）は呼び出し側で入れる。
	void Process(const uint8_t* img, int width, int height, int stride, GcDetection& out);

	// 内部で使う型（GcDetect.cpp）
	struct Blob;
	struct Run { int y, x0, x1, label; };

private:
	struct Window { int x0, y0, x1, y1; };
	bool Search(const uint8_t* img, int w, int h, int stride, const Window& win, bool full, GcDetection& out,
		bool& touchesWindow);

	GcDetectParams p_;
	int lastW_ = 0, lastH_ = 0;
	bool tracking_ = false;
	bool wasTracking_ = false;
	int missed_ = 0;
	double px_ = 0, py_ = 0, vx_ = 0, vy_ = 0;
	int lastBw_ = 0, lastBh_ = 0;
	int pending_ = 0;            // 見失った後、続けて見えた回数
	double pendX_ = 0, pendY_ = 0;
	// 作業領域（毎フレームの確保を避ける）
	std::vector<Run> runs_;
	std::vector<int> parent_;
	std::vector<int> prevRow_, curRow_;
};

// 共通ユーティリティ（GcEngine.cpp）
// searchDirs の順に dllName を探して読み込む。見つからなければ通常の DLL 検索順で読み込む。
HMODULE LoadSdkLibrary(const std::vector<std::wstring>& searchDirs, const wchar_t* dllName,
	std::string& loadedPath, std::string& error);
std::string Narrow(const std::wstring& s);
double QpcMs();
long long UtcFileTime();
// 開始位置の偶奇でベイヤー配列を読み替える。
int ShiftBayer(int bayer, int x, int y);
int AlignDown(int v, int align);

} // namespace gc
