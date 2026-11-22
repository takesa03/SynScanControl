// GcDetect.cpp
// ISS の検出（Phase 3、FR-V3〜V6）。OpenCV を使わず、1 回の走査で済む処理だけで組む（NFR-5: 5 ms 以下）。
//
// 1. 探索範囲（追跡中は予測位置の周りの窓、それ以外は全画面）のヒストグラムから、
//    背景（中央値）とノイズ（MAD × 1.4826）と最大輝度を求める。
// 2. 閾値 = 背景 + max(minContrast, sigma × ノイズ, peakFraction × (最大 - 背景))。
// 3. 閾値以上の画素を、行ごとの連続区間（ラン）にして 8 近傍でつなぎ、領域ごとに
//    面積、Σ(輝度 - 背景)、輝度重心、外接矩形、最大輝度を求める。
// 4. mergeDistance 以内の領域を 1 つの像にまとめる（EXTENDED は太陽電池パネルが分かれて写るため、
//    POINT は照準線などの細い線で像が割れるため）。
//    線状の領域（枠線・照準線）は、まとめる前に除く。
// 5. 面積、最大輝度（minPeak）、形、予測位置からの距離で候補を捨て、残りから明るさと距離で 1 つ選ぶ。
// 6. 信頼度 = コントラスト、面積、画面端（見切れ）、移動量、似た候補の有無 の積。
// 7. 信頼度が十分なら追跡を更新する。lostFrames 回続けて見失ったら全画面探索に戻る（FR-V5）。
//    見失った後は、同じ場所に confirmFrames 回続けて見えるまで LOW のままにする（一瞬の誤検出で補正しない）。
#define NOMINMAX
#include "GcCamera.h"
#include <algorithm>
#include <climits>
#include <cmath>
#include <cstring>

namespace gc {

void DefaultDetectParams(int mode, GcDetectParams& p) {
	memset(&p, 0, sizeof(p));
	p.mode = mode;
	if (mode == GC_DETECT_EXTENDED) {
		p.minArea = 15;
		p.maxArea = 0;
		p.minContrast = 30;
		p.sigma = 6;
		p.peakFraction = 0.2;
		p.maxJump = 80;
		p.trackMargin = 80;
		p.lostFrames = 10;
		p.mergeDistance = 12;
		p.edgeMargin = 2;
		p.minConfidence = 0.5;
		p.minPeak = 0;
		p.confirmFrames = 3;
	} else {
		p.minArea = 3;
		p.maxArea = 2000;
		p.minContrast = 50;
		p.sigma = 6;
		p.peakFraction = 0.5;
		p.maxJump = 40;
		p.trackMargin = 40;
		p.lostFrames = 10;
		p.mergeDistance = 3;  // 細い線（照準線など）で割れた像をまとめる
		p.edgeMargin = 2;
		p.minConfidence = 0.5;
		p.minPeak = 200;
		p.confirmFrames = 3;
	}
}

struct Detector::Blob {
	long long area = 0;
	double sumW = 0, sumWX = 0, sumWY = 0;
	int x0 = INT_MAX, y0 = INT_MAX, x1 = -1, y1 = -1; // 両端を含む
	int peak = 0;

	void Merge(const Blob& b) {
		area += b.area;
		sumW += b.sumW; sumWX += b.sumWX; sumWY += b.sumWY;
		x0 = std::min(x0, b.x0); y0 = std::min(y0, b.y0);
		x1 = std::max(x1, b.x1); y1 = std::max(y1, b.y1);
		peak = std::max(peak, b.peak);
	}
};

namespace {

const int kMaxRuns = 60000;  // これを超えたら雲や薄明とみなして諦める
const int kMaxBlobs = 512;   // 明るい順にこれだけ残す

int Root(std::vector<int>& p, int a) {
	while (p[a] != a) { p[a] = p[p[a]]; a = p[a]; }
	return a;
}

void Unite(std::vector<int>& p, int a, int b) {
	a = Root(p, a); b = Root(p, b);
	if (a == b) return;
	if (a < b) p[b] = a; else p[a] = b;
}

int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

struct Eval {
	int idx = -1;
	double cx = 0, cy = 0, dist = 0, score = 0;
	int flags = 0;
	bool rejected = false;
	bool touchesWindow = false;
};

} // namespace

Detector::Detector() {
	DefaultDetectParams(GC_DETECT_OFF, p_);
}

void Detector::SetParams(const GcDetectParams& p) {
	p_ = p;
	if (p_.minArea < 1) p_.minArea = 1;
	if (p_.maxArea < 0) p_.maxArea = 0;
	if (p_.minContrast < 1) p_.minContrast = 1;
	if (p_.sigma < 0) p_.sigma = 0;
	if (p_.peakFraction < 0) p_.peakFraction = 0;
	if (p_.peakFraction > 0.95) p_.peakFraction = 0.95;
	if (p_.maxJump < 0) p_.maxJump = 0;
	if (p_.trackMargin < 0) p_.trackMargin = 0;
	if (p_.lostFrames < 1) p_.lostFrames = 1;
	if (p_.mergeDistance < 0) p_.mergeDistance = 0;
	if (p_.edgeMargin < 0) p_.edgeMargin = 0;
	if (p_.minConfidence < 0) p_.minConfidence = 0;
	if (p_.minConfidence > 1) p_.minConfidence = 1;
	if (p_.minPeak < 0) p_.minPeak = 0;
	if (p_.minPeak > 255) p_.minPeak = 255;
	if (p_.confirmFrames < 1) p_.confirmFrames = 1;
	Reset();
}

void Detector::Reset() {
	tracking_ = false;
	wasTracking_ = false;
	missed_ = 0;
	vx_ = vy_ = 0;
	pending_ = 0;
}

void Detector::Process(const uint8_t* img, int w, int h, int stride, GcDetection& out) {
	double t0 = QpcMs();
	memset(&out, 0, sizeof(out));
	out.frameWidth = w;
	out.frameHeight = h;
	if (!img || w <= 0 || h <= 0 || stride < w || p_.mode == GC_DETECT_OFF) {
		out.procMs = QpcMs() - t0;
		return;
	}
	if (w != lastW_ || h != lastH_) {
		Reset();
		lastW_ = w; lastH_ = h;
	}

	bool full = !tracking_ || p_.trackMargin <= 0;
	Window win{ 0, 0, w, h };
	if (!full) {
		double ex = px_ + vx_ * (missed_ + 1), ey = py_ + vy_ * (missed_ + 1);
		int half = p_.trackMargin + std::max(lastBw_, lastBh_) / 2 + missed_ * p_.trackMargin / 2;
		win.x0 = Clamp((int)std::floor(ex - half), 0, w);
		win.x1 = Clamp((int)std::ceil(ex + half), 0, w);
		win.y0 = Clamp((int)std::floor(ey - half), 0, h);
		win.y1 = Clamp((int)std::ceil(ey + half), 0, h);
		if (win.x1 - win.x0 < 4 || win.y1 - win.y0 < 4 ||
			(double)(win.x1 - win.x0) * (win.y1 - win.y0) > 0.6 * (double)w * h) {
			full = true;
			win = Window{ 0, 0, w, h };
		}
	}

	bool touchesWindow = false;
	Search(img, w, h, stride, win, full, out, touchesWindow);
	if (!full && touchesWindow) {
		// 像が追跡窓からはみ出している。全画面で探し直す（重心がずれるため）
		bool dummy = false;
		full = true;
		Search(img, w, h, stride, Window{ 0, 0, w, h }, true, out, dummy);
	}
	out.searchFull = full ? 1 : 0;
	out.frameWidth = w;
	out.frameHeight = h;

	// 見失った後の確認: 同じ場所（maxJump 以内）に confirmFrames 回続けて見えるまでは LOW にする
	if (!tracking_ && out.status == GC_DET_OK && p_.confirmFrames > 1) {
		double lim = p_.maxJump > 0 ? p_.maxJump : (double)std::max(w, h);
		double dx = out.x - pendX_, dy = out.y - pendY_;
		if (pending_ > 0 && std::sqrt(dx * dx + dy * dy) <= lim) pending_++;
		else pending_ = 1;
		pendX_ = out.x; pendY_ = out.y;
		if (pending_ < p_.confirmFrames) {
			out.status = GC_DET_LOW;
			out.flags |= GC_DETF_CONFIRMING;
		}
	} else if (!tracking_ && out.status != GC_DET_OK) {
		pending_ = 0;
	}

	// 追跡の更新
	wasTracking_ = tracking_;
	if (out.status == GC_DET_OK) {
		pending_ = 0;
		if (tracking_) {
			double n = missed_ + 1.0;
			double nvx = (out.x - px_) / n, nvy = (out.y - py_) / n;
			vx_ = 0.5 * vx_ + 0.5 * nvx;
			vy_ = 0.5 * vy_ + 0.5 * nvy;
			double lim = p_.maxJump > 0 ? p_.maxJump : (double)std::max(w, h);
			double sp = std::sqrt(vx_ * vx_ + vy_ * vy_);
			if (sp > lim) { vx_ *= lim / sp; vy_ *= lim / sp; }
		} else {
			vx_ = vy_ = 0;
		}
		px_ = out.x; py_ = out.y;
		lastBw_ = out.bboxW; lastBh_ = out.bboxH;
		tracking_ = true;
		missed_ = 0;
	} else if (tracking_) {
		if (++missed_ >= p_.lostFrames) {
			tracking_ = false;
			missed_ = 0;
			vx_ = vy_ = 0;
		}
	}
	out.procMs = QpcMs() - t0;
}

bool Detector::Search(const uint8_t* img, int w, int h, int stride, const Window& win, bool full,
	GcDetection& out, bool& touchesWindow) {
	touchesWindow = false;
	// 前回の探索結果を消す（全画面での探し直しのとき）
	out.status = GC_DET_NONE;
	out.flags = 0;
	out.confidence = 0;
	out.x = out.y = 0;
	out.area = 0;
	out.flux = 0;
	out.bboxX = out.bboxY = out.bboxW = out.bboxH = 0;
	out.candidates = 0;
	if (!tracking_) out.flags |= GC_DETF_REACQUIRE;

	const int x0 = win.x0, y0 = win.y0, x1 = win.x1, y1 = win.y1;
	const long long n = (long long)(x1 - x0) * (y1 - y0);
	if (n <= 0) return false;

	// ---- 1. 背景、ノイズ、最大輝度
	uint32_t hist[256];
	memset(hist, 0, sizeof(hist));
	for (int y = y0; y < y1; y++) {
		const uint8_t* row = img + (size_t)y * stride;
		for (int x = x0; x < x1; x++) hist[row[x]]++;
	}
	int peak = 255;
	while (peak > 0 && hist[peak] == 0) peak--;
	const long long half = (n + 1) / 2;
	int bg = 0;
	{
		long long c = 0;
		for (int v = 0; v < 256; v++) { c += hist[v]; if (c >= half) { bg = v; break; } }
	}
	int mad = 0;
	{
		long long c = hist[bg];
		while (c < half && mad < 255) {
			mad++;
			if (bg - mad >= 0) c += hist[bg - mad];
			if (bg + mad <= 255) c += hist[bg + mad];
		}
	}
	double noise = std::max(0.5, 1.4826 * mad);
	out.background = bg;
	out.noise = noise;
	out.peak = peak;

	// ---- 2. 閾値
	double delta = std::max((double)p_.minContrast, std::max(p_.sigma * noise, p_.peakFraction * (peak - bg)));
	if (delta < 1) delta = 1;
	out.threshold = bg + delta;
	int T = (int)std::ceil(bg + delta);
	if (T > 255 || peak < T) {
		out.flags |= GC_DETF_LOW_CONTRAST;
		return false;
	}

	// ---- 3. ランでの領域分け（8 近傍）
	runs_.clear();
	parent_.clear();
	size_t prevBegin = 0, prevEnd = 0;
	for (int y = y0; y < y1; y++) {
		const uint8_t* row = img + (size_t)y * stride;
		size_t curBegin = runs_.size();
		size_t scan = prevBegin;
		int x = x0;
		while (x < x1) {
			if (row[x] < T) { x++; continue; }
			int s = x;
			while (x < x1 && row[x] >= T) x++;
			int e = x - 1;
			if ((int)runs_.size() >= kMaxRuns) {
				out.flags |= GC_DETF_TOO_MANY;
				return false;
			}
			int label = (int)parent_.size();
			parent_.push_back(label);
			runs_.push_back(Run{ y, s, e, label });
			while (scan < prevEnd && runs_[scan].x1 < s - 1) scan++;
			for (size_t k = scan; k < prevEnd && runs_[k].x0 <= e + 1; k++) Unite(parent_, label, runs_[k].label);
		}
		prevBegin = curBegin;
		prevEnd = runs_.size();
	}

	std::vector<int> index(parent_.size(), -1);
	std::vector<Blob> blobs;
	for (auto& r : runs_) {
		int root = Root(parent_, r.label);
		if (index[root] < 0) { index[root] = (int)blobs.size(); blobs.push_back(Blob()); }
		Blob& b = blobs[index[root]];
		const uint8_t* row = img + (size_t)r.y * stride;
		double sw = 0, swx = 0;
		for (int x = r.x0; x <= r.x1; x++) {
			int v = row[x];
			double wv = (double)(v - bg);
			sw += wv;
			swx += wv * x;
			if (v > b.peak) b.peak = v;
		}
		b.area += r.x1 - r.x0 + 1;
		b.sumW += sw;
		b.sumWX += swx;
		b.sumWY += sw * r.y;
		b.x0 = std::min(b.x0, r.x0); b.x1 = std::max(b.x1, r.x1);
		b.y0 = std::min(b.y0, r.y); b.y1 = std::max(b.y1, r.y);
	}
	if ((int)blobs.size() > kMaxBlobs) {
		std::partial_sort(blobs.begin(), blobs.begin() + kMaxBlobs, blobs.end(),
			[](const Blob& a, const Blob& b) { return a.sumW > b.sumW; });
		blobs.resize(kMaxBlobs);
	}

	// ---- 4. 近い領域をまとめる。EXTENDED では、線状の領域（枠線・照準線）が ISS と混ざらないよう先に除く
	bool droppedLines = false;
	if (p_.mode == GC_DETECT_EXTENDED) {
		auto lineLike = [](const Blob& b) {
			int bw = b.x1 - b.x0 + 1, bh = b.y1 - b.y0 + 1;
			int lo = std::min(bw, bh), hi = std::max(bw, bh);
			double fill = (double)b.area / ((double)bw * bh);
			return (lo <= 2 && hi >= 20) || (hi >= 40 && fill < 0.08);
		};
		size_t before = blobs.size();
		blobs.erase(std::remove_if(blobs.begin(), blobs.end(), lineLike), blobs.end());
		droppedLines = blobs.size() != before;
	}
	std::vector<Blob> cands;
	const int md = p_.mergeDistance;
	if (md > 0 && blobs.size() > 1) {
		std::vector<int> gp(blobs.size());
		for (size_t i = 0; i < gp.size(); i++) gp[i] = (int)i;
		for (size_t i = 0; i < blobs.size(); i++) {
			const Blob& a = blobs[i];
			for (size_t j = i + 1; j < blobs.size(); j++) {
				const Blob& b = blobs[j];
				if (a.x0 - md <= b.x1 && b.x0 <= a.x1 + md && a.y0 - md <= b.y1 && b.y0 <= a.y1 + md)
					Unite(gp, (int)i, (int)j);
			}
		}
		std::vector<int> gi(blobs.size(), -1);
		for (size_t i = 0; i < blobs.size(); i++) {
			int r = Root(gp, (int)i);
			if (gi[r] < 0) { gi[r] = (int)cands.size(); cands.push_back(blobs[i]); }
			else cands[gi[r]].Merge(blobs[i]);
		}
	} else {
		cands.swap(blobs);
	}
	out.candidates = (int)cands.size();
	if (cands.empty()) {
		if (droppedLines) out.flags |= GC_DETF_SHAPE;
		return false;
	}

	// ---- 5. 候補の判定
	double ex = 0, ey = 0;
	if (tracking_) { ex = px_ + vx_ * (missed_ + 1); ey = py_ + vy_ * (missed_ + 1); }
	std::vector<Eval> ev(cands.size());
	for (size_t i = 0; i < cands.size(); i++) {
		const Blob& c = cands[i];
		Eval& e = ev[i];
		e.idx = (int)i;
		if (c.sumW <= 0) { e.rejected = true; continue; }
		e.cx = c.sumWX / c.sumW + 0.5;
		e.cy = c.sumWY / c.sumW + 0.5;
		int bw = c.x1 - c.x0 + 1, bh = c.y1 - c.y0 + 1;
		if (c.area < p_.minArea) { e.flags |= GC_DETF_AREA_SMALL; e.rejected = true; }
		if (p_.maxArea > 0 && c.area > p_.maxArea) { e.flags |= GC_DETF_AREA_LARGE; e.rejected = true; }
		if (c.peak < p_.minPeak) { e.flags |= GC_DETF_DIM; e.rejected = true; }
		{
			int lo = std::min(bw, bh), hi = std::max(bw, bh);
			double fill = (double)c.area / ((double)bw * bh);
			// EXTENDED の線状の領域は、まとめる前に除いてある（まとめた後の外接矩形は ISS でも疎になるので見ない）
			if (p_.mode == GC_DETECT_POINT && ((hi >= 4 * lo && fill < 0.5) || (lo <= 1 && hi >= 6))) {
				e.flags |= GC_DETF_SHAPE; e.rejected = true;
			}
		}
		int em = p_.edgeMargin;
		if (c.x0 < em || c.y0 < em || c.x1 >= w - em || c.y1 >= h - em) e.flags |= GC_DETF_EDGE;
		if (!full && ((c.x0 <= x0 && x0 > 0) || (c.y0 <= y0 && y0 > 0) || (c.x1 >= x1 - 1 && x1 < w) || (c.y1 >= y1 - 1 && y1 < h)))
			e.touchesWindow = true;
		e.score = c.sumW;
		if (tracking_) {
			e.dist = std::sqrt((e.cx - ex) * (e.cx - ex) + (e.cy - ey) * (e.cy - ey));
			if (p_.maxJump > 0) {
				if (e.dist > p_.maxJump) { e.flags |= GC_DETF_JUMP; e.rejected = true; }
				e.score /= 1.0 + (e.dist / p_.maxJump) * (e.dist / p_.maxJump);
			}
		}
	}

	int best = -1, second = -1, brightestRejected = -1;
	for (size_t i = 0; i < ev.size(); i++) {
		if (ev[i].rejected) {
			if (brightestRejected < 0 || cands[i].sumW > cands[brightestRejected].sumW) brightestRejected = (int)i;
			continue;
		}
		if (best < 0 || ev[i].score > ev[best].score) { second = best; best = (int)i; }
		else if (second < 0 || ev[i].score > ev[second].score) second = (int)i;
	}

	auto fill = [&](int i) {
		const Blob& c = cands[i];
		out.x = ev[i].cx;
		out.y = ev[i].cy;
		out.area = (int)std::min<long long>(c.area, INT_MAX);
		out.peak = c.peak;
		out.flux = c.sumW;
		out.bboxX = c.x0; out.bboxY = c.y0;
		out.bboxW = c.x1 - c.x0 + 1; out.bboxH = c.y1 - c.y0 + 1;
		out.flags |= ev[i].flags;
	};

	if (best < 0) {
		// すべて捨てた。原因を見られるよう、捨てた中で最も明るい候補の値を入れる（status は NONE のまま）
		if (brightestRejected >= 0) fill(brightestRejected);
		return false;
	}

	fill(best);
	touchesWindow = ev[best].touchesWindow;

	// ---- 6. 信頼度
	const Blob& c = cands[best];
	double conf = 1.0;
	double cc = std::min(1.0, (c.peak - bg) / (2.0 * p_.minContrast));
	if (cc < 0.75) out.flags |= GC_DETF_LOW_CONTRAST;
	conf *= 0.5 + 0.5 * cc;
	if (c.area < 2LL * p_.minArea) { conf *= 0.7; out.flags |= GC_DETF_AREA_SMALL; }
	if (ev[best].flags & GC_DETF_EDGE) conf *= (p_.mode == GC_DETECT_POINT) ? 0.3 : 0.4;
	if (tracking_ && p_.maxJump > 0) conf *= 1.0 - 0.5 * std::min(1.0, ev[best].dist / p_.maxJump);
	if (second >= 0 && cands[second].sumW >= 0.5 * c.sumW) { conf *= 0.6; out.flags |= GC_DETF_AMBIGUOUS; }
	out.confidence = conf;
	out.status = conf >= p_.minConfidence ? GC_DET_OK : GC_DET_LOW;
	return true;
}

} // namespace gc
