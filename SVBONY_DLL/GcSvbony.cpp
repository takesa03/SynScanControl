// GcSvbony.cpp
// SVBONY カメラ（SVBCameraSDK.dll を実行時に読み込む）。
// 型と定数は include/SVBCameraSDK.h を使うが、関数は GetProcAddress で解決するので、
// SDK を新しい版に差し替えても（関数名が同じなら）このファイルは変えなくてよい（FR-C2）。
// 注意: 既存の open()/take()（SVBONY_DLL.cpp）と同じカメラを同時に使わないこと。
#include "pch.h"
#include "GcCamera.h"
#include "SVBCameraSDK.h"
#include <cstring>

namespace gc {
namespace {

struct SvbApi {
	decltype(&SVBGetNumOfConnectedCameras) GetNum;
	decltype(&SVBGetCameraInfo) GetInfo;
	decltype(&SVBGetCameraProperty) GetProperty;
	decltype(&SVBOpenCamera) Open;
	decltype(&SVBCloseCamera) Close;
	decltype(&SVBGetNumOfControls) GetNumControls;
	decltype(&SVBGetControlCaps) GetControlCaps;
	decltype(&SVBGetControlValue) GetControlValue;
	decltype(&SVBSetControlValue) SetControlValue;
	decltype(&SVBSetOutputImageType) SetImageType;
	decltype(&SVBSetROIFormat) SetRoi;
	decltype(&SVBGetROIFormat) GetRoi;
	decltype(&SVBGetDroppedFrames) GetDropped;
	decltype(&SVBStartVideoCapture) StartVideo;
	decltype(&SVBStopVideoCapture) StopVideo;
	decltype(&SVBGetVideoData) GetVideoData;
	decltype(&SVBSetCameraMode) SetMode;
	decltype(&SVBGetSDKVersion) GetVersion;          // 任意
	decltype(&SVBGetSensorPixelSize) GetPixelSize;   // 任意
};

bool SvbControlType(int control, SVB_CONTROL_TYPE& t) {
	switch (control) {
	case GC_CTL_EXPOSURE_US: t = SVB_EXPOSURE; return true;
	case GC_CTL_GAIN: t = SVB_GAIN; return true;
	case GC_CTL_OFFSET: t = SVB_BLACK_LEVEL; return true;
	case GC_CTL_SPEED: t = SVB_FRAME_SPEED_MODE; return true;
	case GC_CTL_WB_R: t = SVB_WB_R; return true;
	case GC_CTL_WB_G: t = SVB_WB_G; return true;
	case GC_CTL_WB_B: t = SVB_WB_B; return true;
	case GC_CTL_GAMMA: t = SVB_GAMMA; return true;
	case GC_CTL_FLIP: t = SVB_FLIP; return true;
	default: return false;
	}
}

int SvbBayerToGc(int b) {
	switch (b) {
	case SVB_BAYER_RG: return GC_BAYER_RGGB;
	case SVB_BAYER_BG: return GC_BAYER_BGGR;
	case SVB_BAYER_GR: return GC_BAYER_GRBG;
	case SVB_BAYER_GB: return GC_BAYER_GBRG;
	default: return GC_BAYER_NONE;
	}
}

std::string SvbErr(const char* fn, int code) {
	return std::string(fn) + " がエラー " + std::to_string(code) + " を返しました";
}

class SvbCamera : public ICamera {
public:
	SvbCamera(const SvbApi& api, int id, const std::string& model) : api_(api), id_(id), model_(model) {}
	~SvbCamera() override { Close(); }

	bool Initialize(std::string& error) {
		SVB_CAMERA_PROPERTY p = {};
		int r = api_.GetProperty(id_, &p);
		if (r != SVB_SUCCESS) { error = SvbErr("SVBGetCameraProperty", r); return false; }
		maxW_ = (int)p.MaxWidth;
		maxH_ = (int)p.MaxHeight;
		bayer_ = p.IsColorCam ? SvbBayerToGc(p.BayerPattern) : GC_BAYER_NONE;
		maxBin_ = 1;
		for (int i = 0; i < 16 && p.SupportedBins[i] != 0; i++)
			if (p.SupportedBins[i] > maxBin_) maxBin_ = p.SupportedBins[i];
		if (api_.GetPixelSize) {
			float px = 0;
			if (api_.GetPixelSize(id_, &px) == SVB_SUCCESS) pixelUm_ = px;
		}
		api_.SetMode(id_, SVB_MODE_NORMAL);
		color_ = p.IsColorCam != SVB_FALSE;
		can16_ = false;
		for (int i = 0; i < 8 && p.SupportedVideoFormat[i] != SVB_IMG_END; i++)
			if (p.SupportedVideoFormat[i] == (color_ ? SVB_IMG_RAW16 : SVB_IMG_Y16)) can16_ = true;
		r = api_.SetImageType(id_, color_ ? SVB_IMG_RAW8 : SVB_IMG_Y8);
		if (r != SVB_SUCCESS) { error = SvbErr("SVBSetOutputImageType(8bit)", r); return false; }
		// 制御項目の範囲を取得しておく
		int n = 0;
		api_.GetNumControls(id_, &n);
		for (int i = 0; i < n; i++) {
			SVB_CONTROL_CAPS c = {};
			if (api_.GetControlCaps(id_, i, &c) == SVB_SUCCESS) caps_.push_back(c);
		}
		Roi full;
		full.width = maxW_; full.height = maxH_;
		if (SetRoi(full) != GC_OK) { error = lastError_; return false; }
		return true;
	}

	void Close() override {
		if (id_ < 0) return;
		if (video_) api_.StopVideo(id_);
		video_ = false;
		api_.Close(id_);
		id_ = -1;
	}

	void GetCaps(GcCameraCaps& c) override {
		memset(&c, 0, sizeof(c));
		c.maxWidth = maxW_;
		c.maxHeight = maxH_;
		c.isColor = bayer_ != GC_BAYER_NONE;
		c.bayer = bayer_;
		c.maxBin = maxBin_;
		c.bitDepth = can16_ ? 16 : 8;
		c.widthAlign = 8;
		c.heightAlign = 2;
		c.pixelSizeUm = pixelUm_;
		strncpy_s(c.model, model_.c_str(), _TRUNCATE);
	}

	const SVB_CONTROL_CAPS* FindCaps(SVB_CONTROL_TYPE t) const {
		for (auto& c : caps_) if (c.ControlType == t) return &c;
		return nullptr;
	}

	int GetControlCaps(int control, GcControlCaps& c) override {
		memset(&c, 0, sizeof(c));
		if (control == GC_CTL_BIT_DEPTH) {
			c.supported = 1; c.writable = can16_ ? 1 : 0;
			c.minValue = 8; c.maxValue = can16_ ? 16 : 8; c.step = 8; c.value = bits_;
			return GC_OK;
		}
		SVB_CONTROL_TYPE t;
		if (!SvbControlType(control, t)) return GC_ERR_UNSUPPORTED;
		const SVB_CONTROL_CAPS* sc = FindCaps(t);
		if (!sc) return GC_ERR_UNSUPPORTED;
		c.supported = 1;
		c.writable = sc->IsWritable ? 1 : 0;
		c.minValue = (double)sc->MinValue;
		c.maxValue = (double)sc->MaxValue;
		c.step = 1;
		double v = 0;
		if (GetControl(control, v) == GC_OK) c.value = v;
		return GC_OK;
	}

	int SetControl(int control, double value) override {
		if (control == GC_CTL_BIT_DEPTH) {
			int bits = (int)(value + 0.5);
			if (bits != 8 && bits != 16) return GC_ERR_ARG;
			if (bits == 16 && !can16_) return GC_ERR_UNSUPPORTED;
			SVB_IMG_TYPE t = bits == 16 ? (color_ ? SVB_IMG_RAW16 : SVB_IMG_Y16) : (color_ ? SVB_IMG_RAW8 : SVB_IMG_Y8);
			int r = api_.SetImageType(id_, t);
			if (r != SVB_SUCCESS) { SetError(SvbErr("SVBSetOutputImageType", r)); return GC_ERR_SDK; }
			bits_ = bits;
			return GC_OK;
		}
		SVB_CONTROL_TYPE t;
		if (!SvbControlType(control, t) || !FindCaps(t)) return GC_ERR_UNSUPPORTED;
		int r = api_.SetControlValue(id_, t, (long)(value + (value >= 0 ? 0.5 : -0.5)), SVB_FALSE);
		if (r != SVB_SUCCESS) { SetError(SvbErr("SVBSetControlValue", r)); return GC_ERR_SDK; }
		return GC_OK;
	}

	int GetControl(int control, double& value) override {
		if (control == GC_CTL_BIT_DEPTH) { value = bits_; return GC_OK; }
		SVB_CONTROL_TYPE t;
		if (!SvbControlType(control, t) || !FindCaps(t)) return GC_ERR_UNSUPPORTED;
		long v = 0;
		SVB_BOOL a = SVB_FALSE;
		int r = api_.GetControlValue(id_, t, &v, &a);
		if (r != SVB_SUCCESS) { SetError(SvbErr("SVBGetControlValue", r)); return GC_ERR_SDK; }
		value = (double)v;
		return GC_OK;
	}

	int SetRoi(Roi& r) override {
		if (r.bin < 1 || r.bin > maxBin_) r.bin = 1;
		int maxW = maxW_ / r.bin, maxH = maxH_ / r.bin;
		if (r.width <= 0 || r.width > maxW) r.width = maxW;
		if (r.height <= 0 || r.height > maxH) r.height = maxH;
		r.width = AlignDown(r.width, 8);
		r.height = AlignDown(r.height, 2);
		r.x = AlignDown(r.x < 0 ? 0 : r.x, 2);
		r.y = AlignDown(r.y < 0 ? 0 : r.y, 2);
		if (r.x + r.width > maxW) r.x = AlignDown(maxW - r.width, 2);
		if (r.y + r.height > maxH) r.y = AlignDown(maxH - r.height, 2);
		int e = api_.SetRoi(id_, r.x, r.y, r.width, r.height, r.bin);
		if (e != SVB_SUCCESS) { SetError(SvbErr("SVBSetROIFormat", e)); return GC_ERR_SDK; }
		roi_ = r;
		return GC_OK;
	}

	Roi GetRoi() override { return roi_; }

	int StartStream() override {
		if (video_) return GC_OK;
		int r = api_.StartVideo(id_);
		if (r != SVB_SUCCESS) { SetError(SvbErr("SVBStartVideoCapture", r)); return GC_ERR_SDK; }
		video_ = true;
		return GC_OK;
	}

	int StopStream() override {
		if (!video_) return GC_OK;
		api_.StopVideo(id_);
		video_ = false;
		return GC_OK;
	}

	size_t FrameBufferSize() override { return (size_t)roi_.width * roi_.height * (bits_ / 8); }

	int GetFrame(uint8_t* buf, size_t size, GcFrameInfo& info, int timeoutMs) override {
		if (!video_) return GC_ERR_GENERAL;
		size_t need = FrameBufferSize();
		if (size < need) return GC_ERR_BUFFER;
		int r = api_.GetVideoData(id_, buf, (long)need, timeoutMs);
		if (r == SVB_ERROR_TIMEOUT) return 0;
		if (r != SVB_SUCCESS) { SetError(SvbErr("SVBGetVideoData", r)); return GC_ERR_SDK; }
		info.width = roi_.width;
		info.height = roi_.height;
		info.bpp = bits_;
		info.channels = 1;
		info.bytes = (int)need;
		info.bayer = ShiftBayer(bayer_, roi_.x, roi_.y);
		return 1;
	}

	long long SdkDroppedFrames() override {
		int d = 0;
		if (api_.GetDropped(id_, &d) != SVB_SUCCESS) return -1;
		return d;
	}

private:
	SvbApi api_;
	int id_;
	std::string model_;
	int maxW_ = 0, maxH_ = 0, bayer_ = GC_BAYER_NONE, maxBin_ = 1;
	double pixelUm_ = 0;
	std::vector<SVB_CONTROL_CAPS> caps_;
	Roi roi_;
	bool video_ = false;
	bool color_ = false, can16_ = false;
	int bits_ = 8;
};

class SvbProvider : public ICameraProvider {
public:
	const char* Vendor() const override { return "SVB"; }
	bool Loaded() const override { return mod_ != nullptr; }

	bool Load(const std::vector<std::wstring>& dirs) override {
		if (mod_) return true;
		mod_ = LoadSdkLibrary(dirs, L"SVBCameraSDK.dll", dllPath, loadError);
		if (!mod_) return false;
		if (!Resolve()) { mod_ = nullptr; return false; }
		if (api_.GetVersion) { const char* v = api_.GetVersion(); if (v) sdkVersion = v; }
		loadError.clear();
		return true;
	}
	void Unload() override {}

	int Enumerate(std::vector<DeviceEntry>& out) override {
		if (!mod_) return 0;
		int n = api_.GetNum();
		for (int i = 0; i < n; i++) {
			SVB_CAMERA_INFO info = {};
			if (api_.GetInfo(&info, i) != SVB_SUCCESS) continue;
			DeviceEntry e;
			e.model = info.FriendlyName;
			e.serial = info.CameraSN;
			e.native = e.serial.empty() ? ("#" + std::to_string(info.CameraID)) : e.serial;
			e.id = "SVB:" + e.native;
			out.push_back(e);
		}
		return n;
	}

	std::unique_ptr<ICamera> Open(const DeviceEntry& dev, std::string& error) override {
		if (!mod_) { error = "SVBCameraSDK.dll が読み込まれていません"; return nullptr; }
		// CameraID は接続順で変わるので、開く直前にシリアルで探し直す
		int n = api_.GetNum();
		for (int i = 0; i < n; i++) {
			SVB_CAMERA_INFO info = {};
			if (api_.GetInfo(&info, i) != SVB_SUCCESS) continue;
			std::string native = info.CameraSN[0] ? std::string(info.CameraSN) : ("#" + std::to_string(info.CameraID));
			if (native != dev.native) continue;
			int r = api_.Open(info.CameraID);
			if (r != SVB_SUCCESS) { error = SvbErr("SVBOpenCamera", r) + "（他のアプリが使用中の可能性）"; return nullptr; }
			std::unique_ptr<SvbCamera> cam(new SvbCamera(api_, info.CameraID, info.FriendlyName));
			if (!cam->Initialize(error)) return nullptr;
			return std::move(cam);
		}
		error = "SVBONY カメラが見つかりません: " + dev.native;
		return nullptr;
	}

private:
	template <typename T> bool Get(T& fn, const char* name, bool required = true) {
		fn = reinterpret_cast<T>(GetProcAddress(mod_, name));
		if (!fn && required) { loadError = std::string("SVBCameraSDK.dll に ") + name + " がありません"; return false; }
		return true;
	}
	bool Resolve() {
		return Get(api_.GetNum, "SVBGetNumOfConnectedCameras")
			&& Get(api_.GetInfo, "SVBGetCameraInfo")
			&& Get(api_.GetProperty, "SVBGetCameraProperty")
			&& Get(api_.Open, "SVBOpenCamera")
			&& Get(api_.Close, "SVBCloseCamera")
			&& Get(api_.GetNumControls, "SVBGetNumOfControls")
			&& Get(api_.GetControlCaps, "SVBGetControlCaps")
			&& Get(api_.GetControlValue, "SVBGetControlValue")
			&& Get(api_.SetControlValue, "SVBSetControlValue")
			&& Get(api_.SetImageType, "SVBSetOutputImageType")
			&& Get(api_.SetRoi, "SVBSetROIFormat")
			&& Get(api_.GetRoi, "SVBGetROIFormat")
			&& Get(api_.GetDropped, "SVBGetDroppedFrames")
			&& Get(api_.StartVideo, "SVBStartVideoCapture")
			&& Get(api_.StopVideo, "SVBStopVideoCapture")
			&& Get(api_.GetVideoData, "SVBGetVideoData")
			&& Get(api_.SetMode, "SVBSetCameraMode")
			&& Get(api_.GetVersion, "SVBGetSDKVersion", false)
			&& Get(api_.GetPixelSize, "SVBGetSensorPixelSize", false);
	}

	HMODULE mod_ = nullptr;
	SvbApi api_ = {};
};

} // namespace

std::unique_ptr<ICameraProvider> CreateSvbProvider() { return std::unique_ptr<ICameraProvider>(new SvbProvider()); }

} // namespace gc
