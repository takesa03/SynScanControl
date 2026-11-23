// GcSer.cpp
// SER 形式の録画（SerWriter、FR-L2）と再生（"SER:<パス>" のカメラ、FR-L3）。
//
// SER の構成: 178 バイトのヘッダー、フレーム（すべて同じ大きさ）、末尾に各フレームの UTC 時刻（8 バイト × 枚数、任意）。
// 時刻は .NET の DateTime.Ticks（0001-01-01 からの 100 ns 単位）。
// 16bit のデータは、SharpCap など多くのソフトに合わせてリトルエンディアンとして扱う（ヘッダーの LittleEndian 欄は見ない）。
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include "GcCamera.h"

#include <algorithm>
#include <cstring>

namespace gc {
namespace {

#pragma pack(push, 1)
struct SerHeader {
	char fileId[14];      // "LUCAM-RECORDER"
	int32_t luId;
	int32_t colorId;      // 0 モノクロ、8 RGGB、9 GRBG、10 GBRG、11 BGGR、100 RGB、101 BGR
	int32_t littleEndian;
	int32_t width;
	int32_t height;
	int32_t pixelDepth;   // 1 プレーンあたりのビット数
	int32_t frameCount;
	char observer[40];
	char instrument[40];
	char telescope[40];
	int64_t dateTime;     // ローカル時刻（Ticks）
	int64_t dateTimeUtc;  // UTC（Ticks）
};
#pragma pack(pop)
static_assert(sizeof(SerHeader) == 178, "SER ヘッダーは 178 バイト");

const long long kTicksTo1601 = 504911232000000000LL; // 0001-01-01 から 1601-01-01 までの Ticks

int SerColorFromBayer(int bayer) {
	switch (bayer) {
	case GC_BAYER_RGGB: return 8;
	case GC_BAYER_GRBG: return 9;
	case GC_BAYER_GBRG: return 10;
	case GC_BAYER_BGGR: return 11;
	default: return 0;
	}
}

int BayerFromSerColor(int c) {
	switch (c) {
	case 8: return GC_BAYER_RGGB;
	case 9: return GC_BAYER_GRBG;
	case 10: return GC_BAYER_GBRG;
	case 11: return GC_BAYER_BGGR;
	default: return GC_BAYER_NONE;
	}
}

long long LocalTicksFromUtcFileTime(long long ft) {
	FILETIME u, l;
	u.dwLowDateTime = (DWORD)ft; u.dwHighDateTime = (DWORD)(ft >> 32);
	if (!FileTimeToLocalFileTime(&u, &l)) return ft + kTicksTo1601;
	return (((long long)l.dwHighDateTime << 32) | l.dwLowDateTime) + kTicksTo1601;
}

bool ReadAt(HANDLE f, long long off, void* buf, DWORD n) {
	LARGE_INTEGER li; li.QuadPart = off;
	if (!SetFilePointerEx(f, li, nullptr, FILE_BEGIN)) return false;
	DWORD got = 0;
	return ReadFile(f, buf, n, &got, nullptr) && got == n;
}

bool WriteAll(HANDLE f, const void* buf, size_t n) {
	const uint8_t* p = (const uint8_t*)buf;
	while (n > 0) {
		DWORD chunk = (DWORD)std::min<size_t>(n, 64u << 20);
		DWORD done = 0;
		if (!WriteFile(f, p, chunk, &done, nullptr) || done == 0) return false;
		p += done; n -= done;
	}
	return true;
}

std::string Win32Message(DWORD e) {
	return "エラー " + std::to_string(e);
}

// ------------------------------------------------------------------ 再生

class SerCamera : public ICamera {
public:
	~SerCamera() override { Close(); }

	bool Init(const std::wstring& path, const std::string& name, std::string& err) {
		file_ = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
			nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
		if (file_ == INVALID_HANDLE_VALUE) { err = "ファイルを開けません（" + Win32Message(GetLastError()) + "）"; return false; }
		name_ = name;
		SerHeader h;
		if (!ReadAt(file_, 0, &h, sizeof(h)) || memcmp(h.fileId, "LUCAM-RECORDER", 14) != 0) {
			err = "SER ファイルではありません"; return false;
		}
		if (h.width <= 0 || h.height <= 0 || h.pixelDepth < 1 || h.pixelDepth > 16) { err = "SER ヘッダーが不正です"; return false; }
		w_ = h.width; h_ = h.height; depth_ = h.pixelDepth;
		planes_ = (h.colorId == 100 || h.colorId == 101) ? 3 : 1;
		bgr_ = h.colorId == 101;
		bayer_ = BayerFromSerColor(h.colorId);
		bytesPerSample_ = depth_ > 8 ? 2 : 1;
		frameBytes_ = (long long)w_ * h_ * planes_ * bytesPerSample_;
		LARGE_INTEGER sz; GetFileSizeEx(file_, &sz);
		long long avail = (sz.QuadPart - (long long)sizeof(SerHeader)) / frameBytes_;
		count_ = h.frameCount > 0 ? std::min<long long>(h.frameCount, avail) : avail;
		if (count_ <= 0) { err = "フレームがありません"; return false; }
		// 末尾の時刻
		long long tsOff = (long long)sizeof(SerHeader) + count_ * frameBytes_;
		if (sz.QuadPart >= tsOff + count_ * 8) {
			std::vector<long long> t((size_t)count_);
			if (ReadAt(file_, tsOff, t.data(), (DWORD)(count_ * 8))) {
				bool ok = true;
				for (size_t i = 1; i < t.size() && ok; i++) {
					long long d = t[i] - t[i - 1];
					if (d < 0 || d > 100000000LL) ok = false; // 0〜10 秒
				}
				if (ok && t[0] > kTicksTo1601) times_.swap(t);
			}
		}
		raw_.resize((size_t)frameBytes_);
		roi_.x = 0; roi_.y = 0; roi_.width = w_; roi_.height = h_; roi_.bin = 1;
		return true;
	}

	void Close() override {
		if (file_ != INVALID_HANDLE_VALUE) { CloseHandle(file_); file_ = INVALID_HANDLE_VALUE; }
	}

	void GetCaps(GcCameraCaps& c) override {
		memset(&c, 0, sizeof(c));
		c.maxWidth = w_; c.maxHeight = h_;
		c.isColor = bayer_ != GC_BAYER_NONE ? 1 : 0;
		c.bayer = bayer_;
		c.maxBin = bayer_ != GC_BAYER_NONE ? 1 : 4;
		c.bitDepth = 8;
		c.widthAlign = 1; c.heightAlign = 1;
		std::string m = "SER: " + name_;
		strncpy_s(c.model, m.c_str(), _TRUNCATE);
	}

	int GetControlCaps(int control, GcControlCaps& c) override {
		memset(&c, 0, sizeof(c));
		if (control == GC_CTL_PLAY_SPEED) {
			c.supported = 1; c.writable = 1; c.minValue = 0.05; c.maxValue = 20; c.step = 0.05; c.value = speed_;
		} else if (control == GC_CTL_PLAY_POSITION) {
			c.supported = 1; c.writable = 1; c.minValue = 0; c.maxValue = (double)(count_ - 1); c.step = 1; c.value = (double)pos_;
		}
		return GC_OK;
	}

	int SetControl(int control, double v) override {
		if (control == GC_CTL_PLAY_SPEED) { speed_ = std::max(0.05, std::min(20.0, v)); return GC_OK; }
		if (control == GC_CTL_PLAY_POSITION) {
			long long p = (long long)v;
			pos_ = std::max(0LL, std::min(count_ - 1, p));
			lastEmit_ = 0;
			return GC_OK;
		}
		SetError("SER 再生では使えない設定です");
		return GC_ERR_UNSUPPORTED;
	}

	int GetControl(int control, double& v) override {
		if (control == GC_CTL_PLAY_SPEED) { v = speed_; return GC_OK; }
		if (control == GC_CTL_PLAY_POSITION) { v = (double)pos_; return GC_OK; }
		SetError("SER 再生では使えない設定です");
		return GC_ERR_UNSUPPORTED;
	}

	int SetRoi(Roi& r) override {
		int bin = bayer_ != GC_BAYER_NONE ? 1 : std::max(1, std::min(4, r.bin));
		int maxW = w_ / bin, maxH = h_ / bin;
		int w = r.width <= 0 ? maxW : std::min(r.width, maxW);
		int h = r.height <= 0 ? maxH : std::min(r.height, maxH);
		int x = std::max(0, std::min(r.x, maxW - w));
		int y = std::max(0, std::min(r.y, maxH - h));
		if (bayer_ != GC_BAYER_NONE) { x &= ~1; y &= ~1; w &= ~1; h &= ~1; if (w < 2) w = 2; if (h < 2) h = 2; }
		roi_.x = x; roi_.y = y; roi_.width = w; roi_.height = h; roi_.bin = bin;
		r = roi_;
		return GC_OK;
	}
	Roi GetRoi() override { return roi_; }

	int StartStream() override { lastEmit_ = 0; return GC_OK; }
	int StopStream() override { return GC_OK; }
	size_t FrameBufferSize() override { return (size_t)roi_.width * roi_.height; }

	int GetFrame(uint8_t* out, size_t size, GcFrameInfo& info, int timeoutMs) override {
		if (size < FrameBufferSize()) { SetError("バッファが小さい"); return GC_ERR_BUFFER; }
		double now = QpcMs();
		double due = 0;
		if (lastEmit_ > 0) {
			due = lastEmit_ + IntervalMs(pos_) / speed_;
			if (now < due) {
				double wait = due - now;
				if (wait > timeoutMs) { Sleep((DWORD)std::max(0, timeoutMs)); return 0; }
				Sleep((DWORD)wait);
				now = QpcMs();
			}
		}
		if (!ReadAt(file_, (long long)sizeof(SerHeader) + pos_ * frameBytes_, raw_.data(), (DWORD)frameBytes_)) {
			SetError("フレームを読めません（" + Win32Message(GetLastError()) + "）");
			return GC_ERR_SDK;
		}
		Convert(out);
		info.width = roi_.width; info.height = roi_.height;
		info.bpp = 8; info.channels = 1;
		info.bayer = ShiftBayer(bayer_, roi_.x, roi_.y);
		info.bytes = roi_.width * roi_.height;
		if (!times_.empty()) info.utcFileTime = times_[(size_t)pos_] - kTicksTo1601;
		// 予定時刻を基準に次を決める（Sleep の誤差を溜めない）。大きく遅れたら今から数え直す
		lastEmit_ = (due > 0 && now - due < 100) ? due : now;
		pos_++;
		if (pos_ >= count_) { pos_ = 0; } // 最後まで再生したら先頭に戻る
		return 1;
	}

private:
	double IntervalMs(long long next) const {
		if (!times_.empty() && next > 0 && next < (long long)times_.size()) {
			double d = (times_[(size_t)next] - times_[(size_t)next - 1]) / 10000.0;
			return std::max(0.0, std::min(1000.0, d));
		}
		return 1000.0 / 30;
	}

	// 1 サンプルを 8bit に
	inline unsigned Sample(const uint8_t* p) const {
		if (bytesPerSample_ == 1) return depth_ == 8 ? p[0] : std::min(255u, (unsigned)p[0] << (8 - depth_));
		unsigned v = p[0] | (p[1] << 8);
		return (v >> (depth_ - 8)) & 0xFF;
	}

	void Convert(uint8_t* out) const {
		const int bin = roi_.bin, ow = roi_.width, oh = roi_.height;
		const size_t px = (size_t)planes_ * bytesPerSample_;
		const size_t row = (size_t)w_ * px;
		for (int y = 0; y < oh; y++) {
			uint8_t* o = out + (size_t)y * ow;
			for (int x = 0; x < ow; x++) {
				unsigned sum = 0;
				for (int j = 0; j < bin; j++) {
					const uint8_t* p = raw_.data() + (size_t)((roi_.y + y) * bin + j) * row + (size_t)(roi_.x + x) * bin * px;
					for (int i = 0; i < bin; i++, p += px) {
						if (planes_ == 1) sum += Sample(p) * 256;
						else {
							unsigned a = Sample(p), b = Sample(p + bytesPerSample_), c = Sample(p + 2 * bytesPerSample_);
							unsigned r = bgr_ ? c : a, bl = bgr_ ? a : c;
							sum += r * 77 + b * 150 + bl * 29;
						}
					}
				}
				o[x] = (uint8_t)((sum >> 8) / (bin * bin));
			}
		}
	}

	HANDLE file_ = INVALID_HANDLE_VALUE;
	std::string name_;
	int w_ = 0, h_ = 0, depth_ = 8, planes_ = 1, bayer_ = GC_BAYER_NONE, bytesPerSample_ = 1;
	bool bgr_ = false;
	long long frameBytes_ = 0, count_ = 0, pos_ = 0;
	std::vector<long long> times_;
	std::vector<uint8_t> raw_;
	double speed_ = 1.0, lastEmit_ = 0;
	Roi roi_;
};

class SerProvider : public ICameraProvider {
public:
	const char* Vendor() const override { return "SER"; }
	bool Load(const std::vector<std::wstring>&) override { sdkVersion = "SER 再生"; dllPath = "(内蔵)"; return true; }
	bool Loaded() const override { return true; }
	void Unload() override {}
	int Enumerate(std::vector<DeviceEntry>& out) override { out.clear(); return 0; }
	bool AllowMultipleOpen() const override { return true; }

	bool ResolveId(const std::string& id, DeviceEntry& dev, std::string& error) override {
		std::string path = id.substr(4);
		if (path.empty()) { error = "ファイルのパスが空です"; return true; }
		size_t s = path.find_last_of("\\/");
		dev.id = id;
		dev.model = s == std::string::npos ? path : path.substr(s + 1);
		dev.serial = "";
		dev.native = path;
		return true;
	}

	std::unique_ptr<ICamera> Open(const DeviceEntry& dev, std::string& error) override {
		auto cam = std::make_unique<SerCamera>();
		if (!cam->Init(Widen(dev.native), dev.model, error)) return nullptr;
		return cam;
	}
};

} // namespace

// ------------------------------------------------------------------ 録画

bool SerWriter::Open(const std::wstring& path, int width, int height, int bayer, int bpp, std::string& error) {
	Close();
	file_ = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ, nullptr, CREATE_ALWAYS,
		FILE_ATTRIBUTE_NORMAL, nullptr);
	if (file_ == INVALID_HANDLE_VALUE) { error = "録画ファイルを作れません（" + Win32Message(GetLastError()) + "）"; return false; }
	width_ = width; height_ = height;
	bytesPerPixel_ = bpp > 8 ? 2 : 1;
	times_.clear();
	SerHeader h = {};
	memcpy(h.fileId, "LUCAM-RECORDER", 14);
	h.colorId = SerColorFromBayer(bayer);
	h.width = width; h.height = height; h.pixelDepth = bytesPerPixel_ == 2 ? 16 : 8; // 16bit はリトルエンディアン（SharpCap と同じく littleEndian は 0 のまま）
	strncpy_s(h.instrument, "SynScanControl", _TRUNCATE);
	if (!WriteAll(file_, &h, sizeof(h))) {
		error = "録画ファイルに書けません（" + Win32Message(GetLastError()) + "）";
		Close();
		return false;
	}
	return true;
}

bool SerWriter::WriteFrame(const uint8_t* data, size_t bytes, long long utcFileTime, std::string& error) {
	if (file_ == INVALID_HANDLE_VALUE) { error = "録画ファイルが開いていません"; return false; }
	if (bytes != (size_t)width_ * height_ * bytesPerPixel_) { error = "フレームの大きさが違います"; return false; }
	if (!WriteAll(file_, data, bytes)) { error = "書き込みに失敗しました（" + Win32Message(GetLastError()) + "）"; return false; }
	times_.push_back(utcFileTime + kTicksTo1601);
	return true;
}

void SerWriter::Close() {
	if (file_ == INVALID_HANDLE_VALUE) return;
	if (!times_.empty()) WriteAll(file_, times_.data(), times_.size() * sizeof(long long));
	// ヘッダーの枚数と日時を書き直す
	SerHeader h;
	if (ReadAt(file_, 0, &h, sizeof(h))) {
		h.frameCount = (int32_t)times_.size();
		if (!times_.empty()) {
			h.dateTimeUtc = times_[0];
			h.dateTime = LocalTicksFromUtcFileTime(times_[0] - kTicksTo1601);
		}
		LARGE_INTEGER z; z.QuadPart = 0;
		SetFilePointerEx(file_, z, nullptr, FILE_BEGIN);
		WriteAll(file_, &h, sizeof(h));
	}
	CloseHandle(file_);
	file_ = INVALID_HANDLE_VALUE;
}

std::unique_ptr<ICameraProvider> CreateSerProvider() { return std::make_unique<SerProvider>(); }

} // namespace gc
