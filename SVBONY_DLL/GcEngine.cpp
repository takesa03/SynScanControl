// GcEngine.cpp
// 公開 C API（GuideCameraApi.h）の実装と、カメラごとの取得スレッド（CameraSession）。
//
// スレッド設計:
// ・取得中は、SDK の呼び出しをすべて取得スレッドで行う。API 側からの設定変更はコマンドとして
//   キューに入れ、取得スレッドがフレームの合間に実行する（完了まで最大 3 秒待つ）。
// ・停止中は、API を呼んだスレッドで直接 SDK を呼ぶ（セッションごとの ctlMtx で直列化）。
// ・フレームは 2 面のバッファ（書き込み中と最新）で受け渡す。読み出されなかったフレームは
//   新しいフレームで上書きされる（遅延を溜めない）。
#include "pch.h"
#include "GcCamera.h"
#include <atomic>
#include <cmath>
#include <condition_variable>
#include <cstring>
#include <deque>
#include <functional>
#include <map>
#include <mutex>
#include <thread>
#include <timeapi.h>
#pragma comment(lib, "winmm.lib")

namespace gc {

// ------------------------------------------------------------------ ユーティリティ

std::string Narrow(const std::wstring& s) {
	if (s.empty()) return std::string();
	int n = WideCharToMultiByte(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0, nullptr, nullptr);
	std::string r(n, '\0');
	WideCharToMultiByte(CP_UTF8, 0, s.c_str(), (int)s.size(), &r[0], n, nullptr, nullptr);
	return r;
}

std::wstring Widen(const std::string& s) {
	if (s.empty()) return std::wstring();
	int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0);
	std::wstring r(n, L'\0');
	MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), &r[0], n);
	return r;
}

double QpcMs() {
	static LARGE_INTEGER freq = [] { LARGE_INTEGER f; QueryPerformanceFrequency(&f); return f; }();
	LARGE_INTEGER c;
	QueryPerformanceCounter(&c);
	return (double)c.QuadPart * 1000.0 / (double)freq.QuadPart;
}

long long UtcFileTime() {
	FILETIME ft;
	GetSystemTimePreciseAsFileTime(&ft);
	return ((long long)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
}

int AlignDown(int v, int align) {
	if (align <= 1) return v;
	return v - (v % align);
}

int ShiftBayer(int b, int x, int y) {
	if (b == GC_BAYER_NONE) return b;
	if (x & 1) {
		static const int sx[] = { 0, GC_BAYER_GRBG, GC_BAYER_GBRG, GC_BAYER_RGGB, GC_BAYER_BGGR };
		b = sx[b];
	}
	if (y & 1) {
		static const int sy[] = { 0, GC_BAYER_GBRG, GC_BAYER_GRBG, GC_BAYER_BGGR, GC_BAYER_RGGB };
		b = sy[b];
	}
	return b;
}

static std::wstring ModuleDir() {
	HMODULE self = nullptr;
	GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
		reinterpret_cast<LPCWSTR>(&ModuleDir), &self);
	wchar_t path[MAX_PATH] = {};
	GetModuleFileNameW(self, path, MAX_PATH);
	std::wstring p(path);
	size_t k = p.find_last_of(L"\\/");
	return k == std::wstring::npos ? std::wstring() : p.substr(0, k);
}

HMODULE LoadSdkLibrary(const std::vector<std::wstring>& dirs, const wchar_t* name,
	std::string& loadedPath, std::string& error) {
	for (const auto& d : dirs) {
		std::wstring path = d;
		if (!path.empty() && path.back() != L'\\' && path.back() != L'/') path += L'\\';
		path += name;
		if (GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES) continue;
		HMODULE m = LoadLibraryExW(path.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
		if (m) { loadedPath = Narrow(path); return m; }
		error = Narrow(path) + " を読み込めません（エラー " + std::to_string(GetLastError()) + "）";
		return nullptr;
	}
	HMODULE m = LoadLibraryW(name);
	if (m) {
		wchar_t p[MAX_PATH] = {};
		GetModuleFileNameW(m, p, MAX_PATH);
		loadedPath = Narrow(p);
		return m;
	}
	error = Narrow(name) + " が見つかりません";
	return nullptr;
}

// ------------------------------------------------------------------ Recorder
// 取得スレッドからフレームを受け取り、別スレッドで SER に書く。書き込みが追いつかないときは捨てて数える。

class Recorder {
public:
	~Recorder() { Stop(); }

	int Start(const std::wstring& path) {
		Stop();
		std::lock_guard<std::mutex> lk(m_);
		path_ = path;
		width_ = height_ = 0;
		bpp_ = 8;
		recorded_ = 0; dropped_ = 0;
		error_.clear();
		quit_ = false;
		active_ = true;
		thread_ = std::thread(&Recorder::Run, this);
		return GC_OK;
	}

	void Stop() {
		{
			std::lock_guard<std::mutex> lk(m_);
			if (!thread_.joinable()) { active_ = false; return; }
			quit_ = true;
		}
		cv_.notify_all();
		thread_.join();
		std::lock_guard<std::mutex> lk(m_);
		active_ = false;
	}

	// 取得スレッドから呼ぶ。
	void Push(const uint8_t* data, const GcFrameInfo& info) {
		if (!active_.load()) return;
		std::lock_guard<std::mutex> lk(m_);
		if (!active_ || quit_) return;
		if (width_ == 0) { width_ = info.width; height_ = info.height; bayer_ = info.bayer; bpp_ = info.bpp; }
		if (info.width != width_ || info.height != height_ || info.bpp != bpp_ || (bpp_ != 8 && bpp_ != 16) ||
			info.channels != 1 ||
			queue_.size() >= kMaxQueue) {
			dropped_++;
			return;
		}
		Item it;
		if (!free_.empty()) { it.data.swap(free_.back()); free_.pop_back(); }
		it.data.assign(data, data + info.bytes);
		it.utc = info.utcFileTime;
		queue_.push_back(std::move(it));
		cv_.notify_one();
	}

	void Stats(int& recording, long long& recorded, long long& dropped) {
		std::lock_guard<std::mutex> lk(m_);
		recording = active_ ? 1 : 0;
		recorded = recorded_;
		dropped = dropped_;
	}

	std::string Error() {
		std::lock_guard<std::mutex> lk(m_);
		return error_;
	}

private:
	struct Item { std::vector<uint8_t> data; long long utc = 0; };
	static const size_t kMaxQueue = 64;

	void Run() {
		SerWriter w;
		bool failed = false;
		for (;;) {
			Item it;
			{
				std::unique_lock<std::mutex> lk(m_);
				cv_.wait(lk, [&] { return quit_ || !queue_.empty(); });
				if (queue_.empty()) break; // 停止要求で、残りも書き終えた
				it = std::move(queue_.front());
				queue_.pop_front();
			}
			std::string err;
			bool ok = !failed;
			if (ok && !w.IsOpen()) ok = w.Open(path_, width_, height_, bayer_, bpp_, err);
			if (ok) ok = w.WriteFrame(it.data.data(), it.data.size(), it.utc, err);
			if (!ok) failed = true; // 一度失敗したら以降は書かない（ディスク満杯など）
			std::lock_guard<std::mutex> lk(m_);
			if (ok) recorded_++;
			else { dropped_++; if (!err.empty()) error_ = err; }
			free_.push_back(std::move(it.data));
		}
		w.Close();
	}

	std::mutex m_;
	std::condition_variable cv_;
	std::thread thread_;
	std::deque<Item> queue_;
	std::vector<std::vector<uint8_t>> free_;
	std::wstring path_;
	int width_ = 0, height_ = 0, bayer_ = 0, bpp_ = 8;
	long long recorded_ = 0, dropped_ = 0;
	std::string error_;
	std::atomic<bool> active_{ false };
	bool quit_ = false;
};

// ------------------------------------------------------------------ CameraSession

class CameraSession {
public:
	CameraSession(const std::string& id, const std::string& vendor, std::unique_ptr<ICamera> cam)
		: id_(id), vendor_(vendor), cam_(std::move(cam)) {
		ResizeBuffers();
		int sw = 0, sh = 0;
		if (cam_->GetSourceSize(sw, sh)) { sourceW_ = sw; sourceH_ = sh; }
		curRoi_ = cam_->GetRoi();
		DefaultDetectParams(GC_DETECT_OFF, detParams_);
	}
	~CameraSession() { Close(); }

	const std::string& Id() const { return id_; }
	const std::string& Vendor() const { return vendor_; }

	// SDK を呼ぶ処理を実行する。取得中は取得スレッドに依頼する。
	int Run(std::function<int(ICamera&)> fn, std::string& err) {
		std::lock_guard<std::mutex> lk(ctlMtx_);
		if (closed_) return GC_ERR_HANDLE;
		if (!running_) {
			int r = fn(*cam_);
			if (r < 0) err = cam_->LastError();
			return r;
		}
		auto cmd = std::make_shared<Cmd>();
		cmd->fn = fn;
		{
			std::lock_guard<std::mutex> q(qMtx_);
			queue_.push_back(cmd);
		}
		std::unique_lock<std::mutex> w(cmd->m);
		if (!cmd->cv.wait_for(w, std::chrono::milliseconds(3000), [&] { return cmd->done; })) {
			err = "取得スレッドが応答しません";
			return GC_ERR_BUSY;
		}
		if (cmd->result < 0) err = cmd->error;
		return cmd->result;
	}

	int SetRoi(Roi roi, Roi& actual, std::string& err) {
		auto out = std::make_shared<Roi>();
		int r = Run([this, roi, out](ICamera& c) {
			Roi r2 = roi;
			bool live = running_;
			if (live) c.StopStream();
			int e = c.SetRoi(r2);
			*out = c.GetRoi();
			{
				std::lock_guard<std::mutex> d(detMtx_);
				curRoi_ = *out;
				detResetReq_ = true;
			}
			ResizeBuffers();
			if (live) {
				int e2 = c.StartStream();
				if (e == GC_OK) e = e2;
			}
			return e;
		}, err);
		actual = *out;
		return r;
	}

	// ビット深度の変更。SDK によっては取得中に変えられないので停止・再開を挟み、バッファも作り直す
	int SetBitDepth(int bits, std::string& err) {
		return Run([this, bits](ICamera& c) {
			bool live = running_;
			if (live) c.StopStream();
			int e = c.SetControl(GC_CTL_BIT_DEPTH, bits);
			{
				std::lock_guard<std::mutex> d(detMtx_);
				detResetReq_ = true;
			}
			ResizeBuffers();
			if (live) {
				int e2 = c.StartStream();
				if (e == GC_OK) e = e2;
			}
			return e;
		}, err);
	}

	int Start(std::string& err) {
		std::lock_guard<std::mutex> lk(ctlMtx_);
		if (closed_) return GC_ERR_HANDLE;
		if (running_) return GC_OK;
		ResizeBuffers();
		int r = cam_->StartStream();
		if (r < 0) { err = cam_->LastError(); return r; }
		running_ = true;
		thread_ = std::thread(&CameraSession::Loop, this);
		return GC_OK;
	}

	int Stop() {
		std::lock_guard<std::mutex> lk(ctlMtx_);
		return StopLocked();
	}

	void Close() {
		std::lock_guard<std::mutex> lk(ctlMtx_);
		if (closed_) return;
		StopLocked();
		closed_ = true;
		{
			std::lock_guard<std::mutex> f(fMtx_);
			closing_ = true;
		}
		fCv_.notify_all();
		recorder_.Stop();
		cam_->Close();
	}

	int StartRecord(const std::wstring& path) {
		std::lock_guard<std::mutex> lk(ctlMtx_);
		if (closed_) return GC_ERR_HANDLE;
		return recorder_.Start(path);
	}

	int StopRecord() {
		std::lock_guard<std::mutex> lk(ctlMtx_);
		recorder_.Stop();
		return GC_OK;
	}

	std::string RecordError() { return recorder_.Error(); }

	// ---- 検出（Phase 3）
	void SetDetect(const GcDetectParams& p) {
		{
			std::lock_guard<std::mutex> d(detMtx_);
			detParams_ = p;
			detGen_++;
		}
		if (p.mode == GC_DETECT_OFF) {
			std::lock_guard<std::mutex> lk(fMtx_);
			detValid_ = false;
		}
	}

	void ResetDetect() {
		std::lock_guard<std::mutex> d(detMtx_);
		detResetReq_ = true;
	}

	// 模擬カメラは自前のロックで守るので、取得スレッドを止めずに呼べる
	int SetSimObject(double x, double y, double sigma, double amplitude, int visible) {
		return cam_->SetSimObject(x, y, sigma, amplitude, visible);
	}

	int GetDetection(GcDetection* out, long long after, int waitMs) {
		std::unique_lock<std::mutex> lk(fMtx_);
		auto ready = [&] { return closing_ || (detValid_ && detLatest_.frameNo > after); };
		if (waitMs > 0) fCv_.wait_for(lk, std::chrono::milliseconds(waitMs), ready);
		if (closing_) return GC_ERR_HANDLE;
		if (!ready()) return 0;
		*out = detLatest_;
		return 1;
	}

	void SetFpsLimit(double fps) { fpsLimit_.store(fps < 0 ? 0 : fps); }

	int GetFrame(unsigned char* buf, int size, GcFrameInfo* info, long long after, int waitMs) {
		std::unique_lock<std::mutex> lk(fMtx_);
		auto ready = [&] { return closing_ || (readyValid_ && readyInfo_.frameNo > after); };
		if (waitMs > 0) fCv_.wait_for(lk, std::chrono::milliseconds(waitMs), ready);
		if (closing_) return GC_ERR_HANDLE;
		if (!ready()) return 0;
		if (size < readyInfo_.bytes) {
			if (info) { *info = readyInfo_; }
			return GC_ERR_BUFFER;
		}
		memcpy(buf, ready_.data(), readyInfo_.bytes);
		if (info) *info = readyInfo_;
		if (readyUnread_) { readyUnread_ = false; framesRead_++; }
		return 1;
	}

	void GetStats(GcStats& s) {
		std::lock_guard<std::mutex> lk(fMtx_);
		double now = QpcMs();
		Prune(now);
		memset(&s, 0, sizeof(s));
		s.framesCaptured = captured_;
		s.framesRead = framesRead_;
		s.framesSkipped = skipped_;
		s.sdkDropped = sdkDropped_;
		s.errors = errors_;
		s.fps = (double)window_.size();
		if (window_.size() >= 2) {
			double span = window_.back().t - window_.front().t;
			if (span > 0) s.fps = (window_.size() - 1) * 1000.0 / span;
		}
		double sum = 0;
		for (auto& w : window_) sum += w.sdkMs;
		s.avgSdkMs = window_.empty() ? 0 : sum / window_.size();
		s.fpsLimit = fpsLimit_.load();
		s.lastFrameAgeMs = readyValid_ ? now - readyInfo_.qpcMs : -1;
		s.streaming = running_ ? 1 : 0;
		s.sourceWidth = sourceW_;
		s.sourceHeight = sourceH_;
		recorder_.Stats(s.recording, s.framesRecorded, s.recordDropped);
	}

private:
	struct Cmd {
		std::function<int(ICamera&)> fn;
		std::mutex m;
		std::condition_variable cv;
		bool done = false;
		int result = 0;
		std::string error;
	};
	struct Sample { double t; double sdkMs; };

	int StopLocked() {
		if (!running_) return GC_OK;
		running_ = false;
		if (thread_.joinable()) thread_.join();
		cam_->StopStream();
		// 実行されなかったコマンドは中止扱い
		std::deque<std::shared_ptr<Cmd>> left;
		{
			std::lock_guard<std::mutex> q(qMtx_);
			left.swap(queue_);
		}
		for (auto& c : left) {
			std::lock_guard<std::mutex> m(c->m);
			c->done = true; c->result = GC_ERR_BUSY; c->error = "取得停止で中止";
			c->cv.notify_all();
		}
		return GC_OK;
	}

	void ResizeBuffers() {
		size_t n = cam_->FrameBufferSize();
		std::lock_guard<std::mutex> lk(fMtx_);
		if (write_.size() != n) write_.assign(n, 0);
		if (ready_.size() != n) ready_.assign(n, 0);
		readyValid_ = false;
		readyUnread_ = false;
	}

	void DrainCommands() {
		for (;;) {
			std::shared_ptr<Cmd> c;
			{
				std::lock_guard<std::mutex> q(qMtx_);
				if (queue_.empty()) return;
				c = queue_.front();
				queue_.pop_front();
			}
			int r = c->fn(*cam_);
			std::lock_guard<std::mutex> m(c->m);
			c->result = r;
			if (r < 0) c->error = cam_->LastError();
			c->done = true;
			c->cv.notify_all();
		}
	}

	void Prune(double now) {
		while (!window_.empty() && window_.front().t < now - 1000.0) window_.pop_front();
	}

	void Loop() {
		timeBeginPeriod(1); // Sleep(1) を 1 ms 単位にする（取得中のみ）
		double nextDue = 0, nextDropCheck = 0;
		while (running_) {
			DrainCommands();
			if (!running_) break;
			double limit = fpsLimit_.load();
			double now = QpcMs();
			if (limit > 0 && now < nextDue) {
				double wait = nextDue - now;
				Sleep((DWORD)(wait > 5 ? 5 : (wait < 1 ? 1 : wait)));
				continue;
			}
			GcFrameInfo info = {};
			double t0 = QpcMs();
			int r = cam_->GetFrame(write_.data(), write_.size(), info, 50);
			double t1 = QpcMs();
			if (r == 1) {
				info.sdkMs = t1 - t0;
				// 映像源が時刻を持つ（ウィンドウ取り込みの表示時刻など）ならそれを使い、UTC もそこから求める
				long long utcNow = UtcFileTime();
				if (info.qpcMs > 0 && info.qpcMs <= t1 && t1 - info.qpcMs < 10000) {
					if (info.utcFileTime == 0) info.utcFileTime = utcNow - (long long)((t1 - info.qpcMs) * 10000.0);
				} else {
					info.qpcMs = t1;
				}
				if (info.utcFileTime == 0) info.utcFileTime = utcNow;
				if (limit > 0) {
					double iv = 1000.0 / limit;
					nextDue = (nextDue == 0 || t1 - nextDue > iv) ? t1 + iv : nextDue + iv;
				}
				recorder_.Push(write_.data(), info); // 録画中でなければ何もしない
				GcDetection det;
				bool haveDet = Detect(info, det);
				{
					std::lock_guard<std::mutex> lk(fMtx_);
					if (readyUnread_) skipped_++;
					info.frameNo = ++frameNo_;
					write_.swap(ready_);
					readyInfo_ = info;
					readyValid_ = true;
					readyUnread_ = true;
					if (haveDet) {
						det.frameNo = info.frameNo;
						detLatest_ = det;
						detValid_ = true;
					}
					captured_++;
					window_.push_back(Sample{ t1, info.sdkMs });
					Prune(t1);
				}
				fCv_.notify_all();
			} else if (r < 0) {
				{
					std::lock_guard<std::mutex> lk(fMtx_);
					errors_++;
				}
				Sleep(10);
			}
			if (t1 >= nextDropCheck) {
				int sw = 0, sh = 0;
				if (cam_->GetSourceSize(sw, sh)) { sourceW_ = sw; sourceH_ = sh; }
				long long d = cam_->SdkDroppedFrames();
				std::lock_guard<std::mutex> lk(fMtx_);
				sdkDropped_ = d;
				nextDropCheck = t1 + 1000;
			}
		}
		timeEndPeriod(1);
	}

	// 取得スレッドで呼ぶ。検出が止まっているか、8bit 1 チャンネルでなければ false。
	bool Detect(const GcFrameInfo& info, GcDetection& det) {
		Roi roi;
		{
			std::lock_guard<std::mutex> d(detMtx_);
			if (detGen_ != detGenApplied_) {
				detector_.SetParams(detParams_);
				detGenApplied_ = detGen_;
				detResetReq_ = false;
			}
			if (detResetReq_) { detector_.Reset(); detResetReq_ = false; }
			roi = curRoi_;
		}
		if (detector_.Params().mode == GC_DETECT_OFF) return false;
		if ((info.bpp != 8 && info.bpp != 16) || info.channels != 1 || info.width <= 0 || info.height <= 0) return false;
		const uint8_t* img = write_.data();
		int usedShift = 0;
		if (info.bpp == 16) {
			// 検出は 8bit で行う。上位 8bit 固定だと、暗い対象（ストレッチして見る恒星など）が数カウントになって
			// 閾値（minPeak など）を越えられない。そこで、明るい対象が 8bit の上の方に来るようにシフト量を選ぶ。
			// 明るさの目安は「その値以上の画素が kBrightPixels 個ある値」（ホットピクセル 1 個では決まらない）。
			// シフト量はヒステリシス付きで変え、フレームごとに明るさが跳ねないようにする。
			size_t n = (size_t)info.width * info.height;
			if (det8_.size() < n) det8_.resize(n);
			const uint16_t* s = reinterpret_cast<const uint16_t*>(write_.data());
			unsigned hist[256] = {};
			for (size_t i = 0; i < n; i++) hist[s[i] >> 8]++;
			const unsigned kBrightPixels = 5;
			unsigned acc = 0;
			int top = 0;   // 上位 8bit で見た明るさの目安
			for (int v = 255; v >= 0; v--) { acc += hist[v]; if (acc >= kBrightPixels) { top = v; break; } }
			int level;     // 16bit での明るさの目安（上位 8bit が小さいときは下の桁も見る）
			if (top >= 1) level = (top << 8) | 0xFF;
			else {
				unsigned h2[256] = {};
				for (size_t i = 0; i < n; i++) if (s[i] < 256) h2[s[i]]++;
				acc = 0; level = 0;
				for (int v = 255; v >= 0; v--) { acc += h2[v]; if (acc >= kBrightPixels) { level = v; break; } }
			}
			int sh = detShift_;
			if ((level >> sh) > 255) { while (sh < 8 && (level >> sh) > 255) sh++; }
			else if (sh > kMinDetShift && (level >> sh) < 64) { while (sh > kMinDetShift && (level >> (sh - 1)) <= 200) sh--; }
			detShift_ = sh;
			usedShift = sh;
			for (size_t i = 0; i < n; i++) {
				unsigned v = s[i] >> sh;
				det8_[i] = (uint8_t)(v > 255 ? 255 : v);
			}
			img = det8_.data();
		}
		detector_.Process(img, info.width, info.height, info.width, det);
		det.detShift = usedShift;
		det.utcFileTime = info.utcFileTime;
		det.qpcMs = info.qpcMs;
		int bin = roi.bin < 1 ? 1 : roi.bin;
		det.roiX = roi.x;
		det.roiY = roi.y;
		det.bin = bin;
		det.fullX = (roi.x + det.x) * bin;
		det.fullY = (roi.y + det.y) * bin;
		return true;
	}

	std::string id_, vendor_;
	std::unique_ptr<ICamera> cam_;

	std::mutex ctlMtx_;
	bool closed_ = false;
	std::atomic<bool> running_{ false };
	std::thread thread_;

	std::mutex qMtx_;
	std::deque<std::shared_ptr<Cmd>> queue_;

	std::mutex fMtx_;
	std::condition_variable fCv_;
	std::vector<uint8_t> write_, ready_;
	std::vector<uint8_t> det8_; // 16bit のとき検出に渡す 8bit 画像（取得スレッドだけで使う）
	GcFrameInfo readyInfo_ = {};
	bool readyValid_ = false, readyUnread_ = false, closing_ = false;
	long long frameNo_ = 0, captured_ = 0, framesRead_ = 0, skipped_ = 0, sdkDropped_ = -1, errors_ = 0;
	std::deque<Sample> window_;
	std::atomic<double> fpsLimit_{ 0 };
	std::atomic<int> sourceW_{ 0 }, sourceH_{ 0 };
	Recorder recorder_;

	// 検出。detMtx_ は設定の受け渡しだけ、detector_ は取得スレッドだけが触る。結果は fMtx_ で守る
	std::mutex detMtx_;
	GcDetectParams detParams_ = {};
	int detGen_ = 0, detGenApplied_ = -1;
	bool detResetReq_ = false;
	Roi curRoi_;
	Detector detector_;
	// 16bit を検出用の 8bit にするときの右シフト量（8 = 上位 8bit）。暗い対象では小さくして持ち上げる。
	// 下限 4: 12bit のセンサーは上位に詰めて 16bit にするので、4 より小さくしても情報は増えず、雑音だけ増える
	static const int kMinDetShift = 4;
	int detShift_ = 8;
	GcDetection detLatest_ = {};
	bool detValid_ = false;
};

// ------------------------------------------------------------------ レジストリ

namespace {

struct ProviderSlot {
	std::unique_ptr<ICameraProvider> p;
	std::vector<DeviceEntry> devices;
	bool attempted = false;
};

std::mutex g_mtx;
std::vector<ProviderSlot> g_providers;
std::vector<std::wstring> g_dirs;
std::map<int, std::shared_ptr<CameraSession>> g_sessions;
int g_nextHandle = 1;
thread_local std::string t_lastError;

void EnsureProvidersLocked() {
	if (!g_providers.empty()) return;
	g_dirs.insert(g_dirs.begin(), ModuleDir());
	ProviderSlot q; q.p = CreateQhyProvider(); g_providers.push_back(std::move(q));
	ProviderSlot s; s.p = CreateSvbProvider(); g_providers.push_back(std::move(s));
	ProviderSlot m; m.p = CreateSimProvider(); g_providers.push_back(std::move(m));
	ProviderSlot w; w.p = CreateWindowProvider(); g_providers.push_back(std::move(w));
	ProviderSlot f; f.p = CreateSerProvider(); g_providers.push_back(std::move(f));
}

bool VendorHasOpenSessionLocked(const std::string& vendor) {
	for (auto& kv : g_sessions) if (kv.second->Vendor() == vendor) return true;
	return false;
}

// 読み込みを試みる。失敗したら次回の列挙で再試行する（DLL を後から置いた場合のため）。
void LoadLocked(ProviderSlot& slot) {
	if (slot.p->Loaded()) return;
	slot.attempted = true;
	slot.p->Load(g_dirs);
}

void ScanLocked(ProviderSlot& slot) {
	LoadLocked(slot);
	if (!slot.p->Loaded()) { slot.devices.clear(); return; }
	if (VendorHasOpenSessionLocked(slot.p->Vendor())) return; // 開いている間は再走査しない
	std::vector<DeviceEntry> list;
	slot.p->Enumerate(list);
	slot.devices.swap(list);
}

std::shared_ptr<CameraSession> Find(int h) {
	std::lock_guard<std::mutex> lk(g_mtx);
	auto it = g_sessions.find(h);
	if (it == g_sessions.end()) { t_lastError = "無効なハンドル"; return nullptr; }
	return it->second;
}

void Copy(char* dst, size_t n, const std::string& s) { strncpy_s(dst, n, s.c_str(), _TRUNCATE); }

int Fail(int code, const std::string& msg) {
	t_lastError = msg;
	return code;
}

} // namespace
} // namespace gc

using namespace gc;

// ------------------------------------------------------------------ C API

GC_API int gc_GetApiVersion(void) { return GC_API_VERSION; }

GC_API int gc_AddSdkSearchDir(const wchar_t* dir) {
	if (!dir || !dir[0]) return Fail(GC_ERR_ARG, "フォルダが空です");
	std::lock_guard<std::mutex> lk(g_mtx);
	EnsureProvidersLocked();
	g_dirs.push_back(dir);
	return GC_OK;
}

GC_API int gc_GetProviders(GcProviderInfo* list, int maxCount) {
	std::lock_guard<std::mutex> lk(g_mtx);
	EnsureProvidersLocked();
	int n = (int)g_providers.size();
	for (int i = 0; i < n && i < maxCount && list; i++) {
		auto& s = g_providers[i];
		GcProviderInfo& o = list[i];
		memset(&o, 0, sizeof(o));
		Copy(o.vendor, sizeof(o.vendor), s.p->Vendor());
		o.loaded = s.p->Loaded() ? 1 : 0;
		o.cameraCount = (int)s.devices.size();
		Copy(o.sdkVersion, sizeof(o.sdkVersion), s.p->sdkVersion);
		Copy(o.dllPath, sizeof(o.dllPath), s.p->dllPath);
		Copy(o.error, sizeof(o.error), s.attempted ? s.p->loadError : std::string("未読み込み"));
	}
	return n;
}

GC_API int gc_EnumerateCameras(GcCameraInfo* list, int maxCount) {
	std::lock_guard<std::mutex> lk(g_mtx);
	EnsureProvidersLocked();
	int count = 0;
	for (auto& slot : g_providers) {
		ScanLocked(slot);
		for (auto& d : slot.devices) {
			if (list && count < maxCount) {
				GcCameraInfo& o = list[count];
				memset(&o, 0, sizeof(o));
				Copy(o.id, sizeof(o.id), d.id);
				Copy(o.vendor, sizeof(o.vendor), slot.p->Vendor());
				Copy(o.model, sizeof(o.model), d.model);
				Copy(o.serial, sizeof(o.serial), d.serial);
				for (auto& kv : g_sessions) if (kv.second->Id() == d.id) o.openedHere = 1;
			}
			count++;
		}
	}
	return count;
}

GC_API int gc_Open(const char* id) {
	if (!id || !id[0]) return Fail(GC_ERR_ARG, "ID が空です");
	std::string sid(id);
	size_t colon = sid.find(':');
	if (colon == std::string::npos) return Fail(GC_ERR_ARG, "ID の形式が不正です（例 QHY:...）");
	std::string vendor = sid.substr(0, colon);

	std::lock_guard<std::mutex> lk(g_mtx);
	EnsureProvidersLocked();
	ProviderSlot* slot = nullptr;
	for (auto& s : g_providers) if (vendor == s.p->Vendor()) slot = &s;
	if (!slot) return Fail(GC_ERR_NOT_FOUND, "未対応のメーカーです: " + vendor);
	if (!slot->p->AllowMultipleOpen()) {
		for (auto& kv : g_sessions)
			if (kv.second->Id() == sid) return Fail(GC_ERR_IN_USE, "このカメラは既に開いています");
	}
	LoadLocked(*slot);
	if (!slot->p->Loaded()) return Fail(GC_ERR_NO_SDK, slot->p->loadError);

	DeviceEntry resolved;
	const DeviceEntry* dev = nullptr;
	std::string err;
	if (slot->p->ResolveId(sid, resolved, err)) {
		// 列挙に出ない ID（ウィンドウ、ファイル）
		if (!err.empty()) return Fail(GC_ERR_NOT_FOUND, err);
		dev = &resolved;
	} else {
		for (auto& d : slot->devices) if (d.id == sid) dev = &d;
		if (!dev) {
			ScanLocked(*slot);
			for (auto& d : slot->devices) if (d.id == sid) dev = &d;
		}
	}
	if (!dev) return Fail(GC_ERR_NOT_FOUND, "カメラが見つかりません: " + sid);

	std::unique_ptr<ICamera> cam = slot->p->Open(*dev, err);
	if (!cam) return Fail(GC_ERR_IN_USE, err);
	int h = g_nextHandle++;
	g_sessions[h] = std::make_shared<CameraSession>(sid, vendor, std::move(cam));
	return h;
}

GC_API int gc_Close(int handle) {
	std::shared_ptr<CameraSession> s;
	{
		std::lock_guard<std::mutex> lk(g_mtx);
		auto it = g_sessions.find(handle);
		if (it == g_sessions.end()) return Fail(GC_ERR_HANDLE, "無効なハンドル");
		s = it->second;
		g_sessions.erase(it);
	}
	s->Close();
	return GC_OK;
}

GC_API int gc_Shutdown(void) {
	std::map<int, std::shared_ptr<CameraSession>> all;
	{
		std::lock_guard<std::mutex> lk(g_mtx);
		all.swap(g_sessions);
	}
	for (auto& kv : all) kv.second->Close();
	std::lock_guard<std::mutex> lk(g_mtx);
	for (auto& s : g_providers) s.p->Unload();
	return GC_OK;
}

GC_API int gc_GetCaps(int handle, GcCameraCaps* caps) {
	if (!caps) return Fail(GC_ERR_ARG, "caps が null");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	std::string err;
	// ラムダは取得スレッドで遅れて実行されることがあるので、結果は共有オブジェクトで受け取る
	auto out = std::make_shared<GcCameraCaps>();
	int r = s->Run([out](ICamera& c) { c.GetCaps(*out); return GC_OK; }, err);
	if (r < 0) return Fail(r, err);
	*caps = *out;
	return r;
}

GC_API int gc_GetControlCaps(int handle, int control, GcControlCaps* caps) {
	if (!caps) return Fail(GC_ERR_ARG, "caps が null");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	std::string err;
	auto out = std::make_shared<GcControlCaps>();
	int r = s->Run([control, out](ICamera& c) { return c.GetControlCaps(control, *out); }, err);
	*caps = *out;
	return r < 0 ? Fail(r, err.empty() ? "この制御項目は使えません" : err) : r;
}

GC_API int gc_SetControl(int handle, int control, double value) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	std::string err;
	int r = control == GC_CTL_BIT_DEPTH
		? s->SetBitDepth((int)(value + 0.5), err)
		: s->Run([control, value](ICamera& c) { return c.SetControl(control, value); }, err);
	return r < 0 ? Fail(r, err.empty() ? "この制御項目は使えません" : err) : r;
}

GC_API int gc_GetControl(int handle, int control, double* value) {
	if (!value) return Fail(GC_ERR_ARG, "value が null");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	std::string err;
	auto out = std::make_shared<double>(0);
	int r = s->Run([control, out](ICamera& c) { return c.GetControl(control, *out); }, err);
	*value = *out;
	return r < 0 ? Fail(r, err.empty() ? "この制御項目は使えません" : err) : r;
}

GC_API int gc_SetRoi(int handle, int x, int y, int width, int height, int bin) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	Roi r; r.x = x; r.y = y; r.width = width; r.height = height; r.bin = bin;
	Roi actual;
	std::string err;
	int e = s->SetRoi(r, actual, err);
	return e < 0 ? Fail(e, err) : e;
}

GC_API int gc_GetRoi(int handle, int* x, int* y, int* width, int* height, int* bin) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	auto out = std::make_shared<Roi>();
	std::string err;
	int e = s->Run([out](ICamera& c) { *out = c.GetRoi(); return GC_OK; }, err);
	if (e < 0) return Fail(e, err);
	if (x) *x = out->x;
	if (y) *y = out->y;
	if (width) *width = out->width;
	if (height) *height = out->height;
	if (bin) *bin = out->bin;
	return GC_OK;
}

GC_API int gc_SetFpsLimit(int handle, double fps) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	s->SetFpsLimit(fps);
	return GC_OK;
}

GC_API int gc_Start(int handle) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	std::string err;
	int r = s->Start(err);
	return r < 0 ? Fail(r, err) : r;
}

GC_API int gc_Stop(int handle) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	return s->Stop();
}

GC_API int gc_GetFrame(int handle, unsigned char* buffer, int bufferSize, GcFrameInfo* info,
	long long afterFrameNo, int waitMs) {
	if (!buffer && bufferSize > 0) return Fail(GC_ERR_ARG, "buffer が null");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	int r = s->GetFrame(buffer, bufferSize, info, afterFrameNo, waitMs);
	if (r == GC_ERR_BUFFER) t_lastError = "バッファが小さい";
	return r;
}

GC_API int gc_GetStats(int handle, GcStats* stats) {
	if (!stats) return Fail(GC_ERR_ARG, "stats が null");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	s->GetStats(*stats);
	return GC_OK;
}

GC_API int gc_GetLastError(char* buffer, int bufferSize) {
	if (buffer && bufferSize > 0) strncpy_s(buffer, bufferSize, t_lastError.c_str(), _TRUNCATE);
	return (int)t_lastError.size();
}

// ------------------------------------------------------------------ Phase 2

GC_API int gc_EnumerateWindows(GcWindowInfo* list, int maxCount) {
	if (maxCount < 0) return Fail(GC_ERR_ARG, "maxCount が負");
	return EnumerateWindows(list, list ? maxCount : 0);
}

GC_API int gc_StartRecord(int handle, const wchar_t* path) {
	if (!path || !path[0]) return Fail(GC_ERR_ARG, "ファイルのパスが空です");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	return s->StartRecord(path);
}

GC_API int gc_StopRecord(int handle) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	int r = s->StopRecord();
	std::string e = s->RecordError();
	if (!e.empty()) t_lastError = e;
	return r;
}

// ------------------------------------------------------------------ Phase 3

GC_API int gc_GetDefaultDetectParams(int mode, GcDetectParams* params) {
	if (!params) return Fail(GC_ERR_ARG, "params が null");
	if (mode < GC_DETECT_OFF || mode > GC_DETECT_EXTENDED) return Fail(GC_ERR_ARG, "検出方式が不正");
	DefaultDetectParams(mode, *params);
	return GC_OK;
}

GC_API int gc_SetDetect(int handle, const GcDetectParams* params) {
	GcDetectParams p;
	if (params) {
		if (params->mode < GC_DETECT_OFF || params->mode > GC_DETECT_EXTENDED) return Fail(GC_ERR_ARG, "検出方式が不正");
		p = *params;
	} else {
		DefaultDetectParams(GC_DETECT_OFF, p);
	}
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	s->SetDetect(p);
	return GC_OK;
}

GC_API int gc_ResetDetect(int handle) {
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	s->ResetDetect();
	return GC_OK;
}

GC_API int gc_GetDetection(int handle, GcDetection* out, long long afterFrameNo, int waitMs) {
	if (!out) return Fail(GC_ERR_ARG, "out が null");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	return s->GetDetection(out, afterFrameNo, waitMs);
}

GC_API int gc_DetectImage(const GcDetectParams* params, const unsigned char* image, int width, int height,
	int stride, GcDetection* out) {
	if (!params || !image || !out) return Fail(GC_ERR_ARG, "引数が null");
	if (width <= 0 || height <= 0 || stride < width) return Fail(GC_ERR_ARG, "画像の大きさが不正");
	if (params->mode < GC_DETECT_OFF || params->mode > GC_DETECT_EXTENDED) return Fail(GC_ERR_ARG, "検出方式が不正");
	Detector d;
	d.SetParams(*params);
	d.Process(image, width, height, stride, *out);
	out->bin = 1;
	out->fullX = out->x;
	out->fullY = out->y;
	return GC_OK;
}

// ------------------------------------------------------------------ Phase 4

GC_API int gc_SimSetObject(int handle, double x, double y, double sigma, double amplitude, int visible) {
	if (visible < -1 || visible > 1) return Fail(GC_ERR_ARG, "visible は -1, 0, 1");
	if (visible == 1 && !(std::isfinite(x) && std::isfinite(y))) return Fail(GC_ERR_ARG, "座標が不正");
	auto s = Find(handle);
	if (!s) return GC_ERR_HANDLE;
	int r = s->SetSimObject(x, y, sigma, amplitude, visible);
	if (r == GC_ERR_UNSUPPORTED) return Fail(r, "模擬カメラではありません");
	return r;
}
