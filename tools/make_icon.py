# SynScanControl のアイコン（白系統）
# 必要なもの: Python 3 と Pillow (pip install pillow)
# WintecTK2Converter のアイコン（角丸の背景・線で描いたモニター・後ろにずらした枠・画面の星）をもとに、
# 画面の中に国際宇宙ステーション（ISS: 長いトラス・大きな太陽電池パネル 4 組・中央の居住モジュール）を置く。
import math, os, sys
from PIL import Image, ImageDraw, ImageFilter

S = 4                      # 描画は 1024px (= 256 x 4) で行い、縮小して滑らかにする
N = 256 * S


def sc(v):
    return int(round(v * S))


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


# ---- 色（白系統。背景は黒に近い青みのグレー）----
BG_TOP = (34, 38, 48)       # 背景（上）
BG_BOT = (18, 20, 27)       # 背景（下）
SCREEN = (22, 26, 35)       # 画面の中
LINE = (246, 249, 253)      # モニターの線
LINE_GLOW = (200, 215, 255)
ECHO = (176, 186, 204)      # 後ろの枠
STAR = (255, 255, 255)
PANEL = (206, 220, 240)     # 太陽電池パネル
PANEL_GRID = (96, 116, 150) # パネルの格子
BODY = (250, 250, 252)      # トラス・モジュール
BODY_SH = (166, 174, 192)


def rounded_mask(size, box, r):
    m = Image.new('L', size, 0)
    ImageDraw.Draw(m).rounded_rectangle(box, r, fill=255)
    return m


def make():
    img = Image.new('RGBA', (N, N), (0, 0, 0, 0))

    grad = Image.new('RGBA', (N, N))
    gd = ImageDraw.Draw(grad)
    for y in range(N):
        gd.line([(0, y), (N, y)], fill=lerp(BG_TOP, BG_BOT, y / N) + (255,))
    img.paste(grad, (0, 0), rounded_mask((N, N), (0, 0, N - 1, N - 1), sc(54)))

    mx0, my0, mx1, my1 = 22, 50, 184, 160
    r = 12

    layer = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    for k, a in ((3, 70), (2, 110), (1, 160)):
        dx, dy = 14 * k, 13 * k
        ld.rounded_rectangle((sc(mx0 + dx), sc(my0 + dy), sc(mx1 + dx), sc(my1 + dy)), sc(r), outline=ECHO + (a,), width=sc(3))
    img.alpha_composite(layer)

    scr = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    ImageDraw.Draw(scr).rounded_rectangle((sc(mx0), sc(my0), sc(mx1), sc(my1)), sc(r), fill=SCREEN + (255,))
    img.alpha_composite(scr)

    st = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    sd = ImageDraw.Draw(st)
    stars = [(40, 64, 1.6), (66, 58, 1.2), (112, 62, 1.4), (156, 66, 1.8), (172, 92, 1.2), (36, 96, 1.0),
             (38, 138, 1.4), (92, 150, 1.2), (140, 152, 1.6), (170, 136, 1.0), (126, 58, 1.0), (60, 150, 1.1)]
    for x, y, rr in stars:
        sd.ellipse((sc(x - rr), sc(y - rr), sc(x + rr), sc(y + rr)), fill=STAR + (200,))
    img.alpha_composite(st)

    # ---- ISS（画面の中央、斜め 25 度）----
    iss = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    d = ImageDraw.Draw(iss)
    cx, cy = 103, 105
    k = 0.88                                   # 全体の縮尺
    ang = math.radians(-25)
    ca, sa = math.cos(ang), math.sin(ang)

    def rot(x, y):
        return (sc(cx + (x * ca - y * sa) * k), sc(cy + (x * sa + y * ca) * k))

    def poly(pts, **kw):
        d.polygon([rot(x, y) for x, y in pts], **kw)

    def line(p, q, fill, w):
        d.line([rot(*p), rot(*q)], fill=fill, width=sc(w * k))

    def box(x0, y0, x1, y1, fill, outline=None):
        poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], fill=fill + (255,), **({'outline': outline + (255,)} if outline else {}))

    # 太陽電池パネル: トラスの両端に 2 組ずつ、トラスをはさんで上下に 1 枚ずつ（計 8 枚）
    for cxp in (-52, -28, 28, 52):
        for sgn in (-1, 1):
            y0, y1 = (3, 28) if sgn > 0 else (-28, -3)
            box(cxp - 7, y0, cxp + 7, y1, PANEL, PANEL_GRID)
            line((cxp, y0), (cxp, y1), PANEL_GRID, 0.9)                 # 中央の縦線
            for gy in (y0 + (y1 - y0) / 3, y0 + 2 * (y1 - y0) / 3):
                line((cxp - 7, gy), (cxp + 7, gy), PANEL_GRID, 0.8)    # 格子の横線
    # トラス（横一直線）
    line((-60, 0), (60, 0), BODY, 2.6)
    # 放熱板（トラスの中央寄り、薄い板）
    for sx in (-1, 1):
        box(sx * 11 - 2.2, 4, sx * 11 + 2.2, 14, BODY_SH)
    # 中央の居住モジュール（トラスと直角に長く伸びる）
    box(-3.6, -15, 3.6, 17, BODY)
    box(0.6, -15, 3.6, 17, BODY_SH)
    box(-3.6, -3, 3.6, 3, BODY_SH)                                     # 結合部
    box(-9, -2.4, 9, 2.4, BODY)                                        # ノード（横の短い筒）
    box(-2.2, 17, 2.2, 22, BODY)                                       # 端のドッキング部

    # 光らせる
    glow_src = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    ImageDraw.Draw(glow_src).rounded_rectangle((sc(mx0), sc(my0), sc(mx1), sc(my1)), sc(r), outline=LINE_GLOW + (255,), width=sc(6))
    img.alpha_composite(glow_src.filter(ImageFilter.GaussianBlur(sc(5))))
    img.alpha_composite(iss.filter(ImageFilter.GaussianBlur(sc(2.5))))
    img.alpha_composite(iss)

    # モニターの線とスタンド
    ol = Image.new('RGBA', (N, N), (0, 0, 0, 0))
    od = ImageDraw.Draw(ol)
    od.rounded_rectangle((sc(mx0), sc(my0), sc(mx1), sc(my1)), sc(r), outline=LINE + (255,), width=sc(5))
    midx = (mx0 + mx1) / 2
    od.rectangle((sc(midx - 4), sc(my1 + 2), sc(midx + 4), sc(my1 + 18)), fill=LINE + (255,))
    od.rounded_rectangle((sc(midx - 26), sc(my1 + 16), sc(midx + 26), sc(my1 + 22)), sc(3), fill=LINE + (255,))
    img.alpha_composite(ol)

    return img.resize((256, 256), Image.LANCZOS)


if __name__ == '__main__':
    # 使い方: python tools/make_icon.py [--preview]
    #   SynScanControl/AppIcon.ico (16〜256 px) を作り直す。--preview で各サイズを並べた見本 (tools/icon_preview.png) も作る
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    icon = make()
    sizes = [16, 24, 32, 48, 64, 128, 256]
    ico = os.path.join(root, 'SynScanControl', 'AppIcon.ico')
    icon.save(ico, format='ICO', sizes=[(s, s) for s in sizes])
    print('saved', ico)
    if '--preview' in sys.argv:
        prev = [256, 64, 48, 32, 24, 16]
        W = sum(prev) + 20 * (len(prev) + 1)
        sheet = Image.new('RGBA', (W, 2 * (256 + 40)), (255, 255, 255, 255))
        ImageDraw.Draw(sheet).rectangle((0, 256 + 40, W, 2 * (256 + 40)), fill=(32, 32, 32, 255))
        x = 20
        for s in prev:
            im = icon.resize((s, s), Image.LANCZOS)
            for row in (0, 1):
                sheet.alpha_composite(im, (x, row * (256 + 40) + 20 + (256 - s) // 2))
            x += s + 20
        p = os.path.join(root, 'tools', 'icon_preview.png')
        sheet.save(p)
        print('saved', p)
