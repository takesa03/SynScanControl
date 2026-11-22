// GcSim.cpp
// 模擬カメラ（ID "SIM:0" と "SIM:1"）。実機なしで取得経路・UI・負荷・閉ループ制御を試すために使う。
// 1920x1080 の 8bit モノクロ。暗い背景にノイズを乗せ、明るい点（ISS の代わり）がゆっくり円を描いて動く。
// SIM:0 はガイド向けの小さな点、SIM:1 はメイン向けの広がった像（sigma 6 px）。
// フレーム間隔は露出時間（下限 1 ms）。ゲインで点の明るさ、オフセットで背景の明るさが変わる。
// gc_SimSetObject で点の位置を外から与えると、円運動の代わりにその位置に描く（Phase 4 の模擬架台）。
#include "pch.h"
#include "GcCamera.h"
#include <cmath>
#include <cstring>
#include <mutex>

namespace gc {
namespace {

const int SIM_W = 1920, SIM_H = 1080;

class SimCamera : public ICamera {
public:
	explicit SimCamera(int index) : index_(index) {
		Roi full; full.width = SIM_W; full.height = SIM_H;
		SetRoi(full);
	}

	int SetSimObject(double x, double y, double sigma, double amplitude, int visible) override {
		std::lock_guard<std::mutex> lk(objMtx_);
		objMode_ = visible;
		objX_ = x; objY_ = y;
		objSigma_ = sigma > 0 ? sigma : 0;
		objAmp_ = amplitude;
		return GC_OK;
	}
	void Close() override {}

	void GetCaps(GcCameraCaps& c) override {
		memset(&c, 0, sizeof(c));
		c.maxWidth = SIM_W;
		c.maxHeight = SIM_H;
		c.isColor = 0;
		c.bayer = GC_BAYER_NONE;
		c.maxBin = 2;
		c.bitDepth = 8;
		c.widthAlign = 4;
		c.heightAlign = 2;
		c.pixelSizeUm = 2.9;
		strncpy_s(c.model, "Simulator", _TRUNCATE);
	}

	int GetControlCaps(int control, GcControlCaps& c) override {
		memset(&c, 0, sizeof(c));
		switch (control) {
		case GC_CTL_EXPOSURE_US: c.minValue = 1000; c.maxValue = 1000000; c.value = exposureUs_; break;
		case GC_CTL_GAIN: c.minValue = 0; c.maxValue = 100; c.value = gain_; break;
		case GC_CTL_OFFSET: c.minValue = 0; c.maxValue = 100; c.value = offset_; break;
		default: return GC_ERR_UNSUPPORTED;
		}
		c.supported = 1; c.writable = 1; c.step = 1;
		return GC_OK;
	}

	int SetControl(int control, double v) override {
		GcControlCaps c;
		if (GetControlCaps(control, c) != GC_OK) return GC_ERR_UNSUPPORTED;
		if (v < c.minValue) v = c.minValue;
		if (v > c.maxValue) v = c.maxValue;
		if (control == GC_CTL_EXPOSURE_US) exposureUs_ = v;
		else if (control == GC_CTL_GAIN) gain_ = v;
		else offset_ = v;
		return GC_OK;
	}

	int GetControl(int control, double& v) override {
		GcControlCaps c;
		int r = GetControlCaps(control, c);
		v = c.value;
		return r;
	}

	int SetRoi(Roi& r) override {
		if (r.bin < 1 || r.bin > 2) r.bin = 1;
		int maxW = SIM_W / r.bin, maxH = SIM_H / r.bin;
		if (r.width <= 0 || r.width > maxW) r.width = maxW;
		if (r.height <= 0 || r.height > maxH) r.height = maxH;
		r.width = AlignDown(r.width, 4);
		r.height = AlignDown(r.height, 2);
		r.x = AlignDown(r.x < 0 ? 0 : r.x, 2);
		r.y = AlignDown(r.y < 0 ? 0 : r.y, 2);
		if (r.x + r.width > maxW) r.x = AlignDown(maxW - r.width, 2);
		if (r.y + r.height > maxH) r.y = AlignDown(maxH - r.height, 2);
		roi_ = r;
		return GC_OK;
	}
	Roi GetRoi() override { return roi_; }

	int StartStream() override { streaming_ = true; t0_ = QpcMs(); next_ = t0_; return GC_OK; }
	int StopStream() override { streaming_ = false; return GC_OK; }
	size_t FrameBufferSize() override { return (size_t)roi_.width * roi_.height; }

	int GetFrame(uint8_t* buf, size_t size, GcFrameInfo& info, int timeoutMs) override {
		if (!streaming_) return GC_ERR_GENERAL;
		if (size < FrameBufferSize()) return GC_ERR_BUFFER;
		double interval = exposureUs_ / 1000.0;
		if (interval < 1) interval = 1;
		double now = QpcMs();
		if (now < next_) {
			double wait = next_ - now;
			if (wait > timeoutMs) { Sleep((DWORD)timeoutMs); return 0; }
			Sleep((DWORD)wait);
		}
		// 遅れが溜まったら追いつかせる（実カメラと同様に古いフレームは無い）
		now = QpcMs();
		next_ += interval;
		if (next_ < now) next_ = now + interval;
		Render(buf, (now - t0_) / 1000.0);
		info.width = roi_.width;
		info.height = roi_.height;
		info.bpp = 8;
		info.channels = 1;
		info.bayer = GC_BAYER_NONE;
		info.bytes = (int)FrameBufferSize();
		return 1;
	}

private:
	void Render(uint8_t* buf, double t) {
		const int w = roi_.width, h = roi_.height, bin = roi_.bin;
		const int bg = (int)(5 + offset_ * 0.5);
		// 背景 + ノイズ（軽い LCG）
		uint32_t s = seed_ = seed_ * 1664525u + 1013904223u;
		const size_t n = (size_t)w * h;
		for (size_t i = 0; i < n; i++) {
			s = s * 1664525u + 1013904223u;
			buf[i] = (uint8_t)(bg + ((s >> 24) & 7));
		}
		// 点の位置（センサー座標）: 既定は中心の周りを半径 300 px、周期 20 秒で回る
		double cx = SIM_W / 2.0 + 300.0 * cos(t * 2 * 3.14159265 / 20.0);
		double cy = SIM_H / 2.0 + 200.0 * sin(t * 2 * 3.14159265 / 20.0);
		double sigma0 = index_ == 1 ? 6.0 : 2.5, amp = 40 + gain_ * 3;
		{
			std::lock_guard<std::mutex> lk(objMtx_);
			if (objMode_ == 0) return; // 描かない
			if (objMode_ == 1) {
				// 外部指定の座標は画素中心が i + 0.5 なので、描画（画素中心 = 整数）に合わせて 0.5 引く
				cx = objX_ - 0.5; cy = objY_ - 0.5;
				if (objSigma_ > 0) sigma0 = objSigma_;
				if (objAmp_ > 0) amp = objAmp_;
			}
		}
		const double px = cx / bin - roi_.x, py = cy / bin - roi_.y;
		const double sigma = sigma0 / bin;
		const int r = (int)(sigma * 4) + 1;
		for (int y = (int)py - r; y <= (int)py + r; y++) {
			if (y < 0 || y >= h) continue;
			for (int x = (int)px - r; x <= (int)px + r; x++) {
				if (x < 0 || x >= w) continue;
				double d2 = (x - px) * (x - px) + (y - py) * (y - py);
				int v = buf[(size_t)y * w + x] + (int)(amp * exp(-d2 / (2 * sigma * sigma)));
				buf[(size_t)y * w + x] = (uint8_t)(v > 255 ? 255 : v);
			}
		}
	}

	int index_;
	std::mutex objMtx_;
	int objMode_ = -1;
	double objX_ = 0, objY_ = 0, objSigma_ = 0, objAmp_ = 0;
	Roi roi_;
	double exposureUs_ = 33333, gain_ = 50, offset_ = 10;
	bool streaming_ = false;
	double t0_ = 0, next_ = 0;
	uint32_t seed_ = 12345;
};

class SimProvider : public ICameraProvider {
public:
	SimProvider() { sdkVersion = "built-in"; dllPath = "(内蔵)"; }
	const char* Vendor() const override { return "SIM"; }
	bool Load(const std::vector<std::wstring>&) override { return true; }
	bool Loaded() const override { return true; }
	void Unload() override {}
	int Enumerate(std::vector<DeviceEntry>& out) override {
		DeviceEntry e;
		e.id = "SIM:0"; e.model = "Simulator"; e.serial = "0"; e.native = "0";
		out.push_back(e);
		e.id = "SIM:1"; e.model = "Simulator (extended)"; e.serial = "1"; e.native = "1";
		out.push_back(e);
		return 2;
	}
	std::unique_ptr<ICamera> Open(const DeviceEntry& dev, std::string&) override {
		return std::unique_ptr<ICamera>(new SimCamera(dev.native == "1" ? 1 : 0));
	}
};

} // namespace

std::unique_ptr<ICameraProvider> CreateSimProvider() { return std::unique_ptr<ICameraProvider>(new SimProvider()); }

} // namespace gc
