# 설치 마법사 그림 만들기 (M13 최종 게이트 뒤 사용자 요청: 설치 화면에 앱 로고. 제거 창은 설치 파일 아이콘(SetupIconFile)을 쓴다).
# 빌드에서 돌리지 않는다. 그림을 바꿀 때만 개발 PC에서 한 번 돌리고, 나온 BMP를 커밋한다.
# 필요: Python 3 + Pillow, Windows 글꼴(Segoe UI Semibold, 맑은 고딕). 실행: python build/installer/wizard-images.py
# 같은 입력이면 같은 바이트 (난수 씨앗 고정).
import os
import random
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..'))
ICON = os.path.join(ROOT, 'src', 'NetPulse.App', 'Assets', 'ClutchLink.ico')
OUT = os.path.join(HERE, 'images')
FONTS = os.path.join(os.environ.get('WINDIR', r'C:\Windows'), 'Fonts')

# Inno Setup 6.4.3 도움말의 그림 영역 크기 (기본 글꼴, 100%·125%·150%·175%·200%·225%·250%). 마법사가 가장 맞는 것을 골라 비율을 지켜 맞춘다.
# 작은 그림 영역은 정사각형이다
LARGE = [(164, 314), (202, 386), (240, 459), (290, 556), (315, 604), (366, 700), (416, 797)]
SMALL = [(58, 58), (71, 71), (85, 85), (103, 103), (112, 112), (129, 129), (147, 147)]

INK = (241, 245, 249)
MUTED = (148, 163, 184)
ACCENT = (125, 211, 252)


def icon(size):
    im = Image.open(ICON)
    im.size = (256, 256)
    return im.convert('RGBA').resize((size, size), Image.LANCZOS)


def font(name, px):
    return ImageFont.truetype(os.path.join(FONTS, name), max(1, round(px)))


def aurora(w, h, seed):
    rnd = random.Random(seed)
    base = Image.new('RGB', (w, h))
    top, bottom = (9, 13, 24), (12, 20, 38)
    d = ImageDraw.Draw(base)
    for y in range(h):
        t = y / max(1, h - 1)
        d.line([(0, y), (w, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)))
    glow = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    for (cx, cy, r, color, alpha) in [
        (0.15, 0.22, 0.75, ACCENT, 150),
        (0.95, 0.55, 0.70, (139, 92, 246), 130),
        (0.25, 0.98, 0.65, (45, 212, 191), 90),
    ]:
        rr = r * w
        g.ellipse([cx * w - rr, cy * h - rr * 0.8, cx * w + rr, cy * h + rr * 0.8], fill=color + (alpha,))
    glow = glow.filter(ImageFilter.GaussianBlur(w * 0.28))
    out = Image.alpha_composite(base.convert('RGBA'), glow)
    # 아주 옅은 결 (앱의 결과 같은 느낌, 밴딩도 줄인다)
    grain = Image.new('L', (w, h))
    grain.putdata([rnd.randint(0, 255) for _ in range(w * h)])
    out = Image.composite(Image.new('RGBA', (w, h), (255, 255, 255, 255)), out, grain.point(lambda v: 6 if v > 250 else 0))
    return out


def glass(img, box, radius):
    """유리 판: 뒤를 흐리게, 옅은 흰 막, 가는 테두리, 위쪽 빛."""
    x0, y0, x1, y1 = [round(v) for v in box]
    mask = Image.new('L', img.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle([x0, y0, x1, y1], radius=radius, fill=255)
    blurred = img.filter(ImageFilter.GaussianBlur(max(2, (x1 - x0) * 0.08)))
    img = Image.composite(blurred, img, mask)
    layer = Image.new('RGBA', img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.rounded_rectangle([x0, y0, x1, y1], radius=radius, fill=(255, 255, 255, 16), outline=(255, 255, 255, 52), width=max(1, round((x1 - x0) / 140)))
    shine = Image.new('L', img.size, 0)
    sd = ImageDraw.Draw(shine)
    span = (y1 - y0) * 0.6
    for y in range(y0, round(y0 + span)):
        sd.line([(x0, y), (x1, y)], fill=round(26 * (1 - (y - y0) / span) ** 2))   # 위에서 아래로 부드럽게 사라지는 빛
    shine = Image.composite(shine, Image.new('L', img.size, 0), mask)
    layer = Image.alpha_composite(layer, Image.merge('RGBA', [Image.new('L', img.size, 255)] * 3 + [shine]))
    return Image.alpha_composite(img, layer)


def centered(d, w, y, text, f, fill):
    l, t, r, b = d.textbbox((0, 0), text, font=f)
    d.text(((w - (r - l)) / 2 - l, y - t), text, font=f, fill=fill)


def large(w, h):
    s = w / 164
    img = aurora(w, h, seed=w * 1000 + h)
    card = (w * 0.12, h * 0.20, w * 0.88, h * 0.20 + w * 0.92)
    img = glass(img, card, radius=round(14 * s))
    ic = round(w * 0.42)
    shadow = Image.new('RGBA', img.size, (0, 0, 0, 0))
    ix, iy = round((w - ic) / 2), round(card[1] + w * 0.12)
    ImageDraw.Draw(shadow).rounded_rectangle([ix, iy + 3 * s, ix + ic, iy + ic + 3 * s], radius=round(ic * 0.22), fill=ACCENT + (70,))
    img = Image.alpha_composite(img, shadow.filter(ImageFilter.GaussianBlur(8 * s)))
    img.alpha_composite(icon(ic), (ix, iy))
    d = ImageDraw.Draw(img)
    centered(d, w, iy + ic + 12 * s, 'ClutchLink', font('seguisb.ttf', 19 * s), INK)
    centered(d, w, card[3] - 20 * s, '게임 중 연결 기록', font('malgun.ttf', 9.5 * s), MUTED)
    return img.convert('RGB')


def small(w, h):
    img = Image.new('RGBA', (w, h), (255, 255, 255, 255))
    ic = round(min(w, h) * 0.86)
    img.alpha_composite(icon(ic), ((w - ic) // 2, (h - ic) // 2))
    return img.convert('RGB')


def main():
    os.makedirs(OUT, exist_ok=True)
    for w, h in LARGE:
        large(w, h).save(os.path.join(OUT, f'wizard-{w}x{h}.bmp'))
    for w, h in SMALL:
        small(w, h).save(os.path.join(OUT, f'wizard-small-{w}x{h}.bmp'))
    print('images:', len(LARGE) + len(SMALL))


if __name__ == '__main__':
    main()
