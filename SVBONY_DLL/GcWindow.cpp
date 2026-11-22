// GcWindow.cpp
// ウィンドウ取り込み（Windows Graphics Capture）を「カメラ」として扱う。ID は "WIN:0x<HWND>" か "WIN:title=<一部>"。
// FR-M1〜M3: SharpCap のプレビュー表示を取り込む。他のウィンドウに隠れていても取り込める（最小化中は取り込めない）。
//
// ・出力は 8bit の輝度（Y = 0.30R + 0.59G + 0.11B）。ROI は取り込んだ画像（枠を含むウィンドウ）の座標で指定する。
// ・ROI の大きさは設定時の値で固定する。ウィンドウの大きさが変わっても出力の大きさは変えず、
//   はみ出した部分は黒にする。大きさの変化は GetSourceSize（統計の sourceWidth/Height）で知らせる（FR-M4）。
// ・フレームの時刻は WGC の SystemRelativeTime（QPC 基準）を使うので、統計の「遅延」に取り込み経路の遅延も含まれる。
// ・取り込み枠（黄色い枠）とマウスカーソルは、OS が対応していれば消す。
// C++/WinRT を使うため、このファイルだけ C++17 でコンパイルする。
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include "GcCamera.h"

#include <d3d11.h>
#include <dxgi.h>
#include <dwmapi.h>
#include <psapi.h>
#include <inspectable.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Metadata.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>

#include <algorithm>
#include <cstring>

#pragma comment(lib, "windowsapp.lib")
#pragma comment(lib, "d3d11.lib")
#pragma comment(lib, "dwmapi.lib")

namespace wgc = winrt::Windows::Graphics::Capture;
namespace wdx = winrt::Windows::Graphics::DirectX;
namespace wd3d = winrt::Windows::Graphics::DirectX::Direct3D11;

namespace gc {
namespace {

// WinRT を呼ぶスレッドを COM に参加させる（STA の UI スレッドならそのまま使う）。
void EnsureCom() {
	thread_local bool done = false;
	if (done) return;
	HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
	(void)hr; // RPC_E_CHANGED_MODE（既に STA）でも呼び出しはできる
	done = true;
}

std::string HrMessage(const winrt::hresult_error& e) {
	char code[32];
	sprintf_s(code, "0x%08X", (unsigned)e.code().value);
	std::string m = winrt::to_string(e.message());
	return m.empty() ? std::string(code) : m + "（" + code + "）";
}

std::string WindowTitle(HWND h) {
	int n = GetWindowTextLengthW(h);
	if (n <= 0) return std::string();
	std::wstring w(n + 1, L'\0');
	n = GetWindowTextW(h, &w[0], n + 1);
	w.resize(n > 0 ? n : 0);
	return Narrow(w);
}

std::string ProcessName(DWORD pid) {
	HANDLE p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
	if (!p) return std::string();
	wchar_t buf[MAX_PATH];
	DWORD n = MAX_PATH;
	std::string r;
	if (QueryFullProcessImageNameW(p, 0, buf, &n)) {
		std::wstring full(buf, n);
		size_t s = full.find_last_of(L"\\/");
		r = Narrow(s == std::wstring::npos ? full : full.substr(s + 1));
	}
	CloseHandle(p);
	return r;
}

bool WindowBounds(HWND h, int& w, int& hgt) {
	RECT r;
	if (FAILED(DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, &r, sizeof(r)))) {
		if (!GetWindowRect(h, &r)) return false;
	}
	w = r.right - r.left;
	hgt = r.bottom - r.top;
	return true;
}

// 取り込み候補になるウィンドウか（表示中、タイトルあり、クローク（非表示の UWP 等）でない、ツールウィンドウでない）。
bool IsCapturable(HWND h) {
	if (!IsWindowVisible(h)) return false; // 最小化中も一覧には出す（開くときに確認する）
	if (GetAncestor(h, GA_ROOT) != h) return false;
	LONG ex = GetWindowLongW(h, GWL_EXSTYLE);
	if (ex & WS_EX_TOOLWINDOW) return false;
	int cloaked = 0;
	if (SUCCEEDED(DwmGetWindowAttribute(h, DWMWA_CLOAKED, &cloaked, sizeof(cloaked))) && cloaked) return false;
	if (GetWindowTextLengthW(h) <= 0) return false;
	int w, hh;
	if (!WindowBounds(h, w, hh) || w <= 0 || hh <= 0) return false;
	return true;
}

std::string HwndText(HWND h) {
	char b[32];
	sprintf_s(b, "0x%llX", (unsigned long long)(uintptr_t)h);
	return b;
}

std::string Lower(std::string s) {
	// UTF-8 のまま ASCII だけ小文字にする（日本語のタイトルはそのまま比較）
	for (auto& c : s) if (c >= 'A' && c <= 'Z') c = (char)(c - 'A' + 'a');
	return s;
}

// ------------------------------------------------------------------ WindowCamera

class WindowCamera : public ICamera {
public:
	WindowCamera(HWND hwnd, const std::string& title) : hwnd_(hwnd), title_(title) {
		event_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	}
	~WindowCamera() override { Close(); if (event_) CloseHandle(event_); }

	bool Init(std::string& err) {
		EnsureCom();
		try {
			UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT;
			D3D_FEATURE_LEVEL fl;
			HRESULT hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, flags, nullptr, 0,
				D3D11_SDK_VERSION, dev_.put(), &fl, ctx_.put());
			if (FAILED(hr)) {
				hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, flags, nullptr, 0,
					D3D11_SDK_VERSION, dev_.put(), &fl, ctx_.put());
			}
			if (FAILED(hr)) { err = "Direct3D 11 デバイスを作れません"; return false; }
			// フレームプールは別スレッドからデバイスを使うので、マルチスレッド保護を有効にする
			if (auto mt = dev_.try_as<ID3D10Multithread>()) mt->SetMultithreadProtected(TRUE);

			auto dxgi = dev_.as<IDXGIDevice>();
			winrt::com_ptr<::IInspectable> insp;
			winrt::check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.get(), insp.put()));
			rtDevice_ = insp.as<wd3d::IDirect3DDevice>();

			auto interop = winrt::get_activation_factory<wgc::GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
			winrt::check_hresult(interop->CreateForWindow(hwnd_, winrt::guid_of<wgc::GraphicsCaptureItem>(),
				winrt::put_abi(item_)));
			auto sz = item_.Size();
			srcW_ = sz.Width; srcH_ = sz.Height;
			closedToken_ = item_.Closed([this](auto&&, auto&&) { windowClosed_ = true; SetEvent(event_); });
		} catch (const winrt::hresult_error& e) {
			err = "ウィンドウを取り込めません: " + HrMessage(e);
			return false;
		}
		roi_.x = 0; roi_.y = 0; roi_.width = srcW_; roi_.height = srcH_; roi_.bin = 1;
		return true;
	}

	void Close() override {
		StopStream();
		if (item_) {
			try { item_.Closed(closedToken_); } catch (...) {}
			item_ = nullptr;
		}
		staging_ = nullptr;
		rtDevice_ = nullptr;
		ctx_ = nullptr;
		dev_ = nullptr;
	}

	void GetCaps(GcCameraCaps& c) override {
		memset(&c, 0, sizeof(c));
		c.maxWidth = srcW_;
		c.maxHeight = srcH_;
		c.isColor = 0;
		c.bayer = GC_BAYER_NONE;
		c.maxBin = 4;
		c.bitDepth = 8;
		c.widthAlign = 1;
		c.heightAlign = 1;
		c.pixelSizeUm = 0;
		std::string m = "ウィンドウ: " + title_;
		strncpy_s(c.model, m.c_str(), _TRUNCATE);
	}

	int GetControlCaps(int, GcControlCaps& c) override { memset(&c, 0, sizeof(c)); return GC_OK; }
	int SetControl(int, double) override { SetError("ウィンドウ取り込みには設定項目がありません"); return GC_ERR_UNSUPPORTED; }
	int GetControl(int, double&) override { SetError("ウィンドウ取り込みには設定項目がありません"); return GC_ERR_UNSUPPORTED; }

	int SetRoi(Roi& r) override {
		int bin = std::max(1, std::min(4, r.bin));
		int maxW = std::max(1, srcW_ / bin), maxH = std::max(1, srcH_ / bin);
		int w = r.width <= 0 ? maxW : std::min(r.width, maxW);
		int h = r.height <= 0 ? maxH : std::min(r.height, maxH);
		int x = std::max(0, std::min(r.x, maxW - w));
		int y = std::max(0, std::min(r.y, maxH - h));
		roi_.x = x; roi_.y = y; roi_.width = w; roi_.height = h; roi_.bin = bin;
		r = roi_;
		staging_ = nullptr;
		return GC_OK;
	}
	Roi GetRoi() override { return roi_; }

	int StartStream() override {
		EnsureCom();
		if (session_) return GC_OK;
		if (windowClosed_ || !IsWindow(hwnd_)) { SetError("ウィンドウが閉じられています"); return GC_ERR_NOT_FOUND; }
		try {
			auto sz = item_.Size();
			poolSize_ = sz;
			pool_ = wgc::Direct3D11CaptureFramePool::CreateFreeThreaded(rtDevice_,
				wdx::DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, sz);
			arrivedToken_ = pool_.FrameArrived([this](auto&&, auto&&) { SetEvent(event_); });
			session_ = pool_.CreateCaptureSession(item_);
			try { session_.IsCursorCaptureEnabled(false); } catch (...) {}
			try { session_.IsBorderRequired(false); } catch (...) {}
			session_.StartCapture();
		} catch (const winrt::hresult_error& e) {
			SetError("取り込みを開始できません: " + HrMessage(e));
			StopStream();
			return GC_ERR_SDK;
		}
		return GC_OK;
	}

	int StopStream() override {
		try {
			if (pool_) pool_.FrameArrived(arrivedToken_);
			if (session_) session_.Close();
			if (pool_) pool_.Close();
		} catch (...) {}
		session_ = nullptr;
		pool_ = nullptr;
		return GC_OK;
	}

	size_t FrameBufferSize() override { return (size_t)roi_.width * roi_.height; }

	bool GetSourceSize(int& w, int& h) override { w = srcW_; h = srcH_; return true; }

	int GetFrame(uint8_t* buf, size_t size, GcFrameInfo& info, int timeoutMs) override {
		EnsureCom();
		if (windowClosed_) { SetError("ウィンドウが閉じられました"); return GC_ERR_NOT_FOUND; }
		if (!pool_) { SetError("取り込みが開始されていません"); return GC_ERR_GENERAL; }
		size_t need = FrameBufferSize();
		if (size < need) { SetError("バッファが小さい"); return GC_ERR_BUFFER; }
		try {
			wgc::Direct3D11CaptureFrame frame = Latest();
			if (!frame) {
				if (WaitForSingleObject(event_, (DWORD)std::max(0, timeoutMs)) != WAIT_OBJECT_0) {
					// 更新が無いだけか、ウィンドウが無くなったか（Closed が届かないことがあるので確かめる）
					if (!IsWindow(hwnd_)) windowClosed_ = true;
					if (windowClosed_) { SetError("ウィンドウが閉じられました"); return GC_ERR_NOT_FOUND; }
					return 0;
				}
				if (windowClosed_) { SetError("ウィンドウが閉じられました"); return GC_ERR_NOT_FOUND; }
				frame = Latest();
				if (!frame) return 0;
			}
			int r = Convert(frame, buf, info);
			auto cs = frame.ContentSize();
			frame.Close();
			if (cs.Width != poolSize_.Width || cs.Height != poolSize_.Height) {
				// ウィンドウの大きさが変わった。プールを作り直す（出力の大きさは変えない）
				srcW_ = cs.Width; srcH_ = cs.Height;
				poolSize_ = cs;
				pool_.Recreate(rtDevice_, wdx::DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, cs);
			}
			return r;
		} catch (const winrt::hresult_error& e) {
			SetError("取り込みエラー: " + HrMessage(e));
			return GC_ERR_SDK;
		}
	}

private:
	// 溜まっているフレームのうち最新のものだけを返す（古いものは捨てる）。
	wgc::Direct3D11CaptureFrame Latest() {
		wgc::Direct3D11CaptureFrame last{ nullptr };
		for (;;) {
			auto f = pool_.TryGetNextFrame();
			if (!f) break;
			if (last) last.Close();
			last = f;
		}
		return last;
	}

	int Convert(const wgc::Direct3D11CaptureFrame& frame, uint8_t* out, GcFrameInfo& info) {
		auto access = frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
		winrt::com_ptr<ID3D11Texture2D> tex;
		winrt::check_hresult(access->GetInterface(IID_PPV_ARGS(tex.put())));
		D3D11_TEXTURE2D_DESC td;
		tex->GetDesc(&td);
		auto cs = frame.ContentSize();
		int availW = std::min<int>((int)td.Width, cs.Width);
		int availH = std::min<int>((int)td.Height, cs.Height);

		const int bin = roi_.bin;
		const int sx = roi_.x * bin, sy = roi_.y * bin;
		const int sw = roi_.width * bin, sh = roi_.height * bin;
		// 取り込み画像からはみ出す部分は黒
		int cw = std::max(0, std::min(sw, availW - sx));
		int ch = std::max(0, std::min(sh, availH - sy));

		if (!staging_ || stW_ != sw || stH_ != sh) {
			D3D11_TEXTURE2D_DESC d = {};
			d.Width = sw; d.Height = sh; d.MipLevels = 1; d.ArraySize = 1;
			d.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
			d.SampleDesc.Count = 1;
			d.Usage = D3D11_USAGE_STAGING;
			d.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
			staging_ = nullptr;
			winrt::check_hresult(dev_->CreateTexture2D(&d, nullptr, staging_.put()));
			stW_ = sw; stH_ = sh;
		}
		if (cw > 0 && ch > 0) {
			D3D11_BOX box = { (UINT)sx, (UINT)sy, 0, (UINT)(sx + cw), (UINT)(sy + ch), 1 };
			ctx_->CopySubresourceRegion(staging_.get(), 0, 0, 0, 0, tex.get(), 0, &box);
		}
		D3D11_MAPPED_SUBRESOURCE m;
		winrt::check_hresult(ctx_->Map(staging_.get(), 0, D3D11_MAP_READ, 0, &m));
		const int ow = roi_.width, oh = roi_.height;
		const int vw = cw / bin, vh = ch / bin; // 有効な出力範囲
		const uint8_t* base = (const uint8_t*)m.pData;
		for (int y = 0; y < oh; y++) {
			uint8_t* o = out + (size_t)y * ow;
			if (y >= vh) { memset(o, 0, ow); continue; }
			if (bin == 1) {
				const uint8_t* p = base + (size_t)y * m.RowPitch;
				for (int x = 0; x < vw; x++, p += 4)
					o[x] = (uint8_t)((p[2] * 77 + p[1] * 150 + p[0] * 29) >> 8);
			} else {
				for (int x = 0; x < vw; x++) {
					unsigned sum = 0;
					for (int j = 0; j < bin; j++) {
						const uint8_t* p = base + (size_t)(y * bin + j) * m.RowPitch + (size_t)x * bin * 4;
						for (int i = 0; i < bin; i++, p += 4) sum += p[2] * 77 + p[1] * 150 + p[0] * 29;
					}
					o[x] = (uint8_t)((sum >> 8) / (bin * bin));
				}
			}
			if (vw < ow) memset(o + std::max(0, vw), 0, ow - std::max(0, vw));
		}
		ctx_->Unmap(staging_.get(), 0);

		info.width = ow;
		info.height = oh;
		info.bpp = 8;
		info.channels = 1;
		info.bayer = GC_BAYER_NONE;
		info.bytes = ow * oh;
		// SystemRelativeTime は QPC 基準（100 ns 単位）
		info.qpcMs = frame.SystemRelativeTime().count() / 10000.0;
		return 1;
	}

	HWND hwnd_;
	std::string title_;
	HANDLE event_ = nullptr;
	winrt::com_ptr<ID3D11Device> dev_;
	winrt::com_ptr<ID3D11DeviceContext> ctx_;
	winrt::com_ptr<ID3D11Texture2D> staging_;
	int stW_ = 0, stH_ = 0;
	wd3d::IDirect3DDevice rtDevice_{ nullptr };
	wgc::GraphicsCaptureItem item_{ nullptr };
	wgc::Direct3D11CaptureFramePool pool_{ nullptr };
	wgc::GraphicsCaptureSession session_{ nullptr };
	winrt::Windows::Graphics::SizeInt32 poolSize_{};
	winrt::event_token closedToken_{}, arrivedToken_{};
	std::atomic<bool> windowClosed_{ false };
	std::atomic<int> srcW_{ 0 }, srcH_{ 0 };
	Roi roi_;
};

// ------------------------------------------------------------------ WindowProvider

class WindowProvider : public ICameraProvider {
public:
	const char* Vendor() const override { return "WIN"; }

	bool Load(const std::vector<std::wstring>&) override {
		if (loaded_) return true;
		EnsureCom();
		try {
			if (!wgc::GraphicsCaptureSession::IsSupported()) {
				loadError = "この Windows では Windows Graphics Capture を使えません";
				return false;
			}
		} catch (const winrt::hresult_error& e) {
			loadError = "Windows Graphics Capture を確認できません: " + HrMessage(e);
			return false;
		}
		sdkVersion = "Windows Graphics Capture";
		dllPath = "(OS)";
		loadError.clear();
		loaded_ = true;
		return true;
	}
	bool Loaded() const override { return loaded_; }
	void Unload() override {}

	// ウィンドウはカメラ一覧に出さない（gc_EnumerateWindows で探す）
	int Enumerate(std::vector<DeviceEntry>& out) override { out.clear(); return 0; }

	bool AllowMultipleOpen() const override { return true; }

	bool ResolveId(const std::string& id, DeviceEntry& dev, std::string& error) override {
		std::string rest = id.substr(4); // "WIN:" の後
		HWND h = nullptr;
		if (rest.rfind("title=", 0) == 0) {
			std::string key = Lower(rest.substr(6));
			if (key.empty()) { error = "タイトルが空です"; return true; }
			std::vector<GcWindowInfo> list(512);
			int n = EnumerateWindows(list.data(), (int)list.size());
			for (int i = 0; i < n && i < (int)list.size(); i++) {
				if (Lower(list[i].title).find(key) != std::string::npos) { h = (HWND)(uintptr_t)list[i].hwnd; break; }
			}
			if (!h) { error = "タイトルに \"" + rest.substr(6) + "\" を含むウィンドウが見つかりません"; return true; }
		} else {
			unsigned long long v = 0;
			if (sscanf_s(rest.c_str(), "%llx", &v) != 1 || v == 0) { error = "ウィンドウ ID の形式が不正です: " + id; return true; }
			h = (HWND)(uintptr_t)v;
			if (!IsWindow(h)) { error = "ウィンドウが見つかりません: " + id; return true; }
		}
		dev.id = id;
		dev.model = WindowTitle(h);
		dev.serial = HwndText(h);
		dev.native = dev.serial;
		return true;
	}

	std::unique_ptr<ICamera> Open(const DeviceEntry& dev, std::string& error) override {
		unsigned long long v = 0;
		sscanf_s(dev.native.c_str(), "%llx", &v);
		HWND h = (HWND)(uintptr_t)v;
		if (!IsWindow(h)) { error = "ウィンドウが見つかりません"; return nullptr; }
		if (IsIconic(h)) { error = "ウィンドウが最小化されています。元に戻してから開いてください"; return nullptr; }
		auto cam = std::make_unique<WindowCamera>(h, dev.model);
		if (!cam->Init(error)) return nullptr;
		return cam;
	}

private:
	bool loaded_ = false;
};

struct EnumCtx {
	GcWindowInfo* list;
	int max;
	int count;
	DWORD selfPid;
};

BOOL CALLBACK EnumProc(HWND h, LPARAM lp) {
	auto* c = (EnumCtx*)lp;
	if (!IsCapturable(h)) return TRUE;
	DWORD pid = 0;
	GetWindowThreadProcessId(h, &pid);
	if (pid == c->selfPid) return TRUE;
	if (c->count < c->max && c->list) {
		GcWindowInfo& o = c->list[c->count];
		memset(&o, 0, sizeof(o));
		o.hwnd = (long long)(uintptr_t)h;
		WindowBounds(h, o.width, o.height);
		o.pid = (int)pid;
		strncpy_s(o.title, WindowTitle(h).c_str(), _TRUNCATE);
		strncpy_s(o.process, ProcessName(pid).c_str(), _TRUNCATE);
	}
	c->count++;
	return TRUE;
}

} // namespace

int EnumerateWindows(GcWindowInfo* list, int maxCount) {
	EnumCtx c = { list, maxCount, 0, GetCurrentProcessId() };
	EnumWindows(EnumProc, (LPARAM)&c);
	return c.count;
}

std::unique_ptr<ICameraProvider> CreateWindowProvider() { return std::make_unique<WindowProvider>(); }

} // namespace gc
