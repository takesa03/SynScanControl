// GcQhy.cpp
// QHYCCD カメラ（qhyccd.dll を実行時に読み込む）。実機のガイドカメラは QHY5III462C。
// API は QHYCCD SDK の qhyccd.h に基づく（x64 なので呼び出し規約の違いは無い）。
// 手順: OpenQHYCCD → SetQHYCCDStreamMode(1=ライブ) → InitQHYCCD → 8bit・デベイヤー無効 →
//       SetQHYCCDBinMode → SetQHYCCDResolution → BeginQHYCCDLive → GetQHYCCDLiveFrame（ポーリング）
#include "pch.h"
#include "GcCamera.h"
#include <cstring>
#include <mutex>

namespace gc {
namespace {

// qhyccd.h の CONTROL_ID のうち使うもの（SDK の版で番号が変わらない範囲）
enum QhyControl {
	Q_CONTROL_WBR = 2,
	Q_CONTROL_WBB = 3,
	Q_CONTROL_WBG = 4,
	Q_CONTROL_GAMMA = 5,
	Q_CONTROL_GAIN = 6,
	Q_CONTROL_OFFSET = 7,
	Q_CONTROL_EXPOSURE = 8,
	Q_CONTROL_SPEED = 9,
	Q_CONTROL_TRANSFERBIT = 10,
	Q_CONTROL_USBTRAFFIC = 12,
	Q_CAM_COLOR = 20,
	Q_CAM_BIN1X1MODE = 21,
	Q_CAM_BIN2X2MODE = 22,
	Q_CAM_BIN3X3MODE = 23,
	Q_CAM_BIN4X4MODE = 24,
	Q_CAM_8BITS = 34,
};
const uint32_t QHY_SUCCESS = 0;
const uint32_t QHY_ERROR = 0xFFFFFFFF;

typedef void* qhyccd_handle;
struct QhyApi {
	uint32_t(*InitResource)();
	uint32_t(*ReleaseResource)();
	uint32_t(*Scan)();
	uint32_t(*GetId)(uint32_t, char*);
	uint32_t(*GetModel)(char*, char*);
	qhyccd_handle(*Open)(char*);
	uint32_t(*Close)(qhyccd_handle);
	uint32_t(*SetStreamMode)(qhyccd_handle, uint8_t);
	uint32_t(*Init)(qhyccd_handle);
	uint32_t(*IsControlAvailable)(qhyccd_handle, int);
	uint32_t(*SetParam)(qhyccd_handle, int, double);
	double(*GetParam)(qhyccd_handle, int);
	uint32_t(*GetParamMinMaxStep)(qhyccd_handle, int, double*, double*, double*);
	uint32_t(*SetResolution)(qhyccd_handle, uint32_t, uint32_t, uint32_t, uint32_t);
	uint32_t(*GetMemLength)(qhyccd_handle);
	uint32_t(*BeginLive)(qhyccd_handle);
	uint32_t(*GetLiveFrame)(qhyccd_handle, uint32_t*, uint32_t*, uint32_t*, uint32_t*, uint8_t*);
	uint32_t(*StopLive)(qhyccd_handle);
	uint32_t(*SetBinMode)(qhyccd_handle, uint32_t, uint32_t);
	uint32_t(*SetBitsMode)(qhyccd_handle, uint32_t);
	uint32_t(*GetChipInfo)(qhyccd_handle, double*, double*, uint32_t*, uint32_t*, double*, double*, uint32_t*);
	uint32_t(*SetDebayerOnOff)(qhyccd_handle, bool);
	uint32_t(*GetSdkVersion)(uint32_t*, uint32_t*, uint32_t*, uint32_t*); // 任意
	void(*SetLogLevel)(uint8_t);                                       // 任意
	void(*EnableMessage)(bool);                                        // 任意
};

int QhyControlId(int control) {
	switch (control) {
	case GC_CTL_EXPOSURE_US: return Q_CONTROL_EXPOSURE;
	case GC_CTL_GAIN: return Q_CONTROL_GAIN;
	case GC_CTL_OFFSET: return Q_CONTROL_OFFSET;
	case GC_CTL_USB_TRAFFIC: return Q_CONTROL_USBTRAFFIC;
	case GC_CTL_SPEED: return Q_CONTROL_SPEED;
	case GC_CTL_WB_R: return Q_CONTROL_WBR;
	case GC_CTL_WB_G: return Q_CONTROL_WBG;
	case GC_CTL_WB_B: return Q_CONTROL_WBB;
	case GC_CTL_GAMMA: return Q_CONTROL_GAMMA;
	default: return -1;
	}
}

// qhyccd.h の BAYER_ID: GB=1, GR=2, BG=3, RG=4
int QhyBayerToGc(uint32_t b) {
	switch (b) {
	case 1: return GC_BAYER_GBRG;
	case 2: return GC_BAYER_GRBG;
	case 3: return GC_BAYER_BGGR;
	case 4: return GC_BAYER_RGGB;
	default: return GC_BAYER_NONE;
	}
}

class QhyCamera : public ICamera {
public:
	QhyCamera(const QhyApi& api, qhyccd_handle h, const std::string& model)
		: api_(api), h_(h), model_(model) {}
	~QhyCamera() override { Close(); }

	bool Initialize(std::string& error) {
		if (api_.SetStreamMode(h_, 1) != QHY_SUCCESS) { error = "SetQHYCCDStreamMode(ライブ) に失敗"; return false; }
		if (api_.Init(h_) != QHY_SUCCESS) { error = "InitQHYCCD に失敗"; return false; }
		double chipW, chipH, pixW, pixH; uint32_t bpp;
		if (api_.GetChipInfo(h_, &chipW, &chipH, &imageW_, &imageH_, &pixW, &pixH, &bpp) != QHY_SUCCESS) {
			error = "GetQHYCCDChipInfo に失敗"; return false;
		}
		pixelUm_ = pixW;
		uint32_t color = api_.IsControlAvailable(h_, Q_CAM_COLOR);
		bayer_ = (color >= 1 && color <= 4) ? QhyBayerToGc(color) : GC_BAYER_NONE;
		if (bayer_ != GC_BAYER_NONE) api_.SetDebayerOnOff(h_, false); // RAW のまま受け取る
		// 開いた直後は 8bit 出力。16bit は GC_CTL_BIT_DEPTH で切り替える（停止中に呼ばれる）
		can16_ = api_.IsControlAvailable(h_, Q_CONTROL_TRANSFERBIT) == QHY_SUCCESS;
		ApplyBits(8);
		maxBin_ = 1;
		if (api_.IsControlAvailable(h_, Q_CAM_BIN2X2MODE) == QHY_SUCCESS) maxBin_ = 2;
		if (api_.IsControlAvailable(h_, Q_CAM_BIN3X3MODE) == QHY_SUCCESS) maxBin_ = 3;
		if (api_.IsControlAvailable(h_, Q_CAM_BIN4X4MODE) == QHY_SUCCESS) maxBin_ = 4;
		Roi full; full.width = (int)imageW_; full.height = (int)imageH_; full.bin = 1;
		if (SetRoi(full) != GC_OK) { error = lastError_; return false; }
		return true;
	}

	void Close() override {
		if (!h_) return;
		if (live_) api_.StopLive(h_);
		live_ = false;
		api_.Close(h_);
		h_ = nullptr;
	}

	void GetCaps(GcCameraCaps& c) override {
		memset(&c, 0, sizeof(c));
		c.maxWidth = (int)imageW_;
		c.maxHeight = (int)imageH_;
		c.isColor = bayer_ != GC_BAYER_NONE;
		c.bayer = bayer_;
		c.maxBin = maxBin_;
		c.bitDepth = can16_ ? 16 : 8;
		c.widthAlign = 4;
		c.heightAlign = 2;
		c.pixelSizeUm = pixelUm_;
		strncpy_s(c.model, model_.c_str(), _TRUNCATE);
	}

	int ApplyBits(int bits) {
		if (bits != 8 && bits != 16) return GC_ERR_ARG;
		if (bits == 16 && !can16_) return GC_ERR_UNSUPPORTED;
		if (can16_) api_.SetParam(h_, Q_CONTROL_TRANSFERBIT, bits);
		if (api_.SetBitsMode(h_, (uint32_t)bits) != QHY_SUCCESS && bits == 16) {
			SetError("SetQHYCCDBitsMode(16) に失敗");
			api_.SetParam(h_, Q_CONTROL_TRANSFERBIT, 8);
			api_.SetBitsMode(h_, 8);
			bits_ = 8;
			return GC_ERR_SDK;
		}
		bits_ = bits;
		return GC_OK;
	}

	int GetControlCaps(int control, GcControlCaps& c) override {
		memset(&c, 0, sizeof(c));
		if (control == GC_CTL_BIT_DEPTH) {
			c.supported = 1; c.writable = can16_ ? 1 : 0;
			c.minValue = 8; c.maxValue = can16_ ? 16 : 8; c.step = 8; c.value = bits_;
			return GC_OK;
		}
		int id = QhyControlId(control);
		if (id < 0 || api_.IsControlAvailable(h_, id) != QHY_SUCCESS) return GC_ERR_UNSUPPORTED;
		double mn = 0, mx = 0, st = 0;
		if (api_.GetParamMinMaxStep(h_, id, &mn, &mx, &st) != QHY_SUCCESS) return GC_ERR_UNSUPPORTED;
		c.supported = 1;
		c.writable = 1;
		c.minValue = mn;
		c.maxValue = mx;
		c.step = st;
		c.value = api_.GetParam(h_, id);
		return GC_OK;
	}

	int SetControl(int control, double value) override {
		if (control == GC_CTL_BIT_DEPTH) return ApplyBits((int)(value + 0.5));
		int id = QhyControlId(control);
		if (id < 0 || api_.IsControlAvailable(h_, id) != QHY_SUCCESS) return GC_ERR_UNSUPPORTED;
		if (api_.SetParam(h_, id, value) != QHY_SUCCESS) {
			SetError("SetQHYCCDParam に失敗（control " + std::to_string(control) + "）");
			return GC_ERR_SDK;
		}
		return GC_OK;
	}

	int GetControl(int control, double& value) override {
		if (control == GC_CTL_BIT_DEPTH) { value = bits_; return GC_OK; }
		int id = QhyControlId(control);
		if (id < 0 || api_.IsControlAvailable(h_, id) != QHY_SUCCESS) return GC_ERR_UNSUPPORTED;
		value = api_.GetParam(h_, id);
		if (value == (double)QHY_ERROR) return GC_ERR_SDK;
		return GC_OK;
	}

	int SetRoi(Roi& r) override {
		if (r.bin < 1 || r.bin > maxBin_) r.bin = 1;
		int maxW = (int)imageW_ / r.bin, maxH = (int)imageH_ / r.bin;
		if (r.width <= 0 || r.width > maxW) r.width = maxW;
		if (r.height <= 0 || r.height > maxH) r.height = maxH;
		r.width = AlignDown(r.width, 4);
		r.height = AlignDown(r.height, 2);
		r.x = AlignDown(r.x < 0 ? 0 : r.x, 2);
		r.y = AlignDown(r.y < 0 ? 0 : r.y, 2);
		if (r.x + r.width > maxW) r.x = AlignDown(maxW - r.width, 2);
		if (r.y + r.height > maxH) r.y = AlignDown(maxH - r.height, 2);
		if (api_.SetBinMode(h_, r.bin, r.bin) != QHY_SUCCESS) { SetError("SetQHYCCDBinMode に失敗"); return GC_ERR_SDK; }
		if (api_.SetResolution(h_, r.x, r.y, r.width, r.height) != QHY_SUCCESS) {
			SetError("SetQHYCCDResolution に失敗"); return GC_ERR_SDK;
		}
		roi_ = r;
		memLength_ = api_.GetMemLength(h_);
		size_t need = (size_t)r.width * r.height * 2; // 念のため 16bit 分
		if (memLength_ < need) memLength_ = need;
		return GC_OK;
	}

	Roi GetRoi() override { return roi_; }

	int StartStream() override {
		if (live_) return GC_OK;
		if (api_.BeginLive(h_) != QHY_SUCCESS) { SetError("BeginQHYCCDLive に失敗"); return GC_ERR_SDK; }
		live_ = true;
		return GC_OK;
	}

	int StopStream() override {
		if (!live_) return GC_OK;
		api_.StopLive(h_);
		live_ = false;
		return GC_OK;
	}

	size_t FrameBufferSize() override { return memLength_; }

	int GetFrame(uint8_t* buf, size_t size, GcFrameInfo& info, int timeoutMs) override {
		if (!live_) return GC_ERR_GENERAL;
		if (size < memLength_) return GC_ERR_BUFFER;
		// GetQHYCCDLiveFrame は新しいフレームが無いと即座にエラーを返すので、短い間隔で問い合わせる
		double deadline = QpcMs() + timeoutMs;
		for (;;) {
			uint32_t w = 0, h = 0, bpp = 0, ch = 0;
			uint32_t r = api_.GetLiveFrame(h_, &w, &h, &bpp, &ch, buf);
			if (r == QHY_SUCCESS && w > 0 && h > 0) {
				info.width = (int)w;
				info.height = (int)h;
				info.bpp = bpp > 8 ? 16 : 8; // 12bit などと報告されても、データは 2 バイト単位
				info.channels = (int)(ch == 0 ? 1 : ch);
				info.bytes = (int)((size_t)w * h * info.channels * (info.bpp / 8));
				info.bayer = ShiftBayer(bayer_, roi_.x, roi_.y);
				return 1;
			}
			if (QpcMs() >= deadline) return 0;
			Sleep(1);
		}
	}

private:
	QhyApi api_;
	qhyccd_handle h_;
	std::string model_;
	uint32_t imageW_ = 0, imageH_ = 0;
	double pixelUm_ = 0;
	int bayer_ = GC_BAYER_NONE;
	int maxBin_ = 1;
	Roi roi_;
	size_t memLength_ = 0;
	bool live_ = false;
	bool can16_ = false;
	int bits_ = 8;
};

class QhyProvider : public ICameraProvider {
public:
	~QhyProvider() override { Unload(); }
	const char* Vendor() const override { return "QHY"; }
	bool Loaded() const override { return mod_ != nullptr && resourceInit_; }

	bool Load(const std::vector<std::wstring>& dirs) override {
		if (Loaded()) return true;
		if (!mod_) {
			mod_ = LoadSdkLibrary(dirs, L"qhyccd.dll", dllPath, loadError);
			if (!mod_) return false;
			if (!Resolve()) { FreeLibrary(mod_); mod_ = nullptr; return false; }
		}
		if (api_.SetLogLevel) api_.SetLogLevel(0);
		if (api_.EnableMessage) api_.EnableMessage(false);
		if (api_.InitResource() != QHY_SUCCESS) { loadError = "InitQHYCCDResource に失敗"; return false; }
		resourceInit_ = true;
		if (api_.GetSdkVersion) {
			uint32_t y = 0, m = 0, d = 0, s = 0;
			api_.GetSdkVersion(&y, &m, &d, &s);
			sdkVersion = std::to_string(y) + "." + std::to_string(m) + "." + std::to_string(d);
		}
		loadError.clear();
		return true;
	}

	void Unload() override {
		if (resourceInit_ && api_.ReleaseResource) api_.ReleaseResource();
		resourceInit_ = false;
		// SDK 内部のスレッドが残る可能性があるので FreeLibrary はしない
	}

	int Enumerate(std::vector<DeviceEntry>& out) override {
		if (!Loaded()) return 0;
		uint32_t n = api_.Scan();
		if (n == QHY_ERROR) return 0;
		for (uint32_t i = 0; i < n; i++) {
			char id[256] = {}, model[256] = {};
			if (api_.GetId(i, id) != QHY_SUCCESS) continue;
			api_.GetModel(id, model);
			DeviceEntry e;
			e.native = id;
			e.id = std::string("QHY:") + id;
			e.model = model[0] ? model : id;
			// QHY の ID は「モデル名-シリアル」の形
			const char* dash = strrchr(id, '-');
			e.serial = dash ? dash + 1 : "";
			out.push_back(e);
		}
		return (int)n;
	}

	std::unique_ptr<ICamera> Open(const DeviceEntry& dev, std::string& error) override {
		if (!Loaded()) { error = "qhyccd.dll が読み込まれていません"; return nullptr; }
		std::vector<char> id(dev.native.begin(), dev.native.end());
		id.push_back(0);
		qhyccd_handle h = api_.Open(id.data());
		if (!h) { error = "OpenQHYCCD に失敗（他のアプリが使用中の可能性）"; return nullptr; }
		std::unique_ptr<QhyCamera> cam(new QhyCamera(api_, h, dev.model));
		if (!cam->Initialize(error)) return nullptr; // デストラクタで閉じる
		return std::move(cam);
	}

private:
	template <typename T> bool Get(T& fn, const char* name, bool required = true) {
		fn = reinterpret_cast<T>(GetProcAddress(mod_, name));
		if (!fn && required) { loadError = std::string("qhyccd.dll に ") + name + " がありません"; return false; }
		return true;
	}
	bool Resolve() {
		return Get(api_.InitResource, "InitQHYCCDResource")
			&& Get(api_.ReleaseResource, "ReleaseQHYCCDResource")
			&& Get(api_.Scan, "ScanQHYCCD")
			&& Get(api_.GetId, "GetQHYCCDId")
			&& Get(api_.GetModel, "GetQHYCCDModel")
			&& Get(api_.Open, "OpenQHYCCD")
			&& Get(api_.Close, "CloseQHYCCD")
			&& Get(api_.SetStreamMode, "SetQHYCCDStreamMode")
			&& Get(api_.Init, "InitQHYCCD")
			&& Get(api_.IsControlAvailable, "IsQHYCCDControlAvailable")
			&& Get(api_.SetParam, "SetQHYCCDParam")
			&& Get(api_.GetParam, "GetQHYCCDParam")
			&& Get(api_.GetParamMinMaxStep, "GetQHYCCDParamMinMaxStep")
			&& Get(api_.SetResolution, "SetQHYCCDResolution")
			&& Get(api_.GetMemLength, "GetQHYCCDMemLength")
			&& Get(api_.BeginLive, "BeginQHYCCDLive")
			&& Get(api_.GetLiveFrame, "GetQHYCCDLiveFrame")
			&& Get(api_.StopLive, "StopQHYCCDLive")
			&& Get(api_.SetBinMode, "SetQHYCCDBinMode")
			&& Get(api_.SetBitsMode, "SetQHYCCDBitsMode")
			&& Get(api_.GetChipInfo, "GetQHYCCDChipInfo")
			&& Get(api_.SetDebayerOnOff, "SetQHYCCDDebayerOnOff")
			&& Get(api_.GetSdkVersion, "GetQHYCCDSDKVersion", false)
			&& Get(api_.SetLogLevel, "SetQHYCCDLogLevel", false)
			&& Get(api_.EnableMessage, "EnableQHYCCDMessage", false);
	}

	HMODULE mod_ = nullptr;
	bool resourceInit_ = false;
	QhyApi api_ = {};
};

} // namespace

std::unique_ptr<ICameraProvider> CreateQhyProvider() { return std::unique_ptr<ICameraProvider>(new QhyProvider()); }

} // namespace gc
