#!/usr/bin/env python3
"""
Gera os GIFs animados dos exercícios a partir das ilustrações do Everkinetic (CC BY-SA 4.0).

Para cada item de src/GymTrack.Infrastructure/Seed/media-manifest.json com o campo "animation", o script baixa
os dois quadros do mesmo exercício no commit fixo do Everkinetic (relaxamento e contração; ou "-1" e "-2" nas
imagens de src/images-web), aplica a mesma adaptação das imagens estáticas (recorte, centralização numa tela de
1200×900 com área segura de 840×740 e duotom: tinta #26211B sobre #F8F4EC, 16 tons) usando O MESMO recorte nos
dois quadros, para que a figura não "pule", e grava um GIF em loop que alterna os quadros a cada segundo.
O primeiro quadro do GIF vem do mesmo desenho usado na imagem estática (o que melhor mostra o movimento); como o
recorte abrange os dois quadros, a figura pode sair um pouco menor que na imagem estática.

Uso (só para regerar os arquivos; o app não acessa a internet):
    pip install pillow cairosvg
    python3 tools/gifs-everkinetic.py
"""
import io
import json
import os
import re
import sys
import tempfile
import urllib.request

import cairosvg
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MANIFEST = os.path.join(ROOT, 'src', 'GymTrack.Infrastructure', 'Seed', 'media-manifest.json')
MEDIA = os.path.join(ROOT, 'src', 'GymTrack.Mobile', 'Resources', 'Raw', 'media')
RAW = 'https://raw.githubusercontent.com/everkinetic/data/{commit}/{path}'
BLOB = re.compile(r'^https://github\.com/everkinetic/data/blob/([0-9a-f]{40})/(.+)$')

CANVAS = (1200, 900)
SAFE = (840, 740)
INK = (0x26, 0x21, 0x1B)
PAPER = (0xF8, 0xF4, 0xEC)
LEVELS = 16
FRAME_MS = 1000


def other_frame(path):
    """Caminho do outro quadro do mesmo exercício."""
    m = re.fullmatch(r'(dist/svg/\d{4})-(tension|relaxation)\.svg', path)
    if m:
        return f"{m.group(1)}-{'relaxation' if m.group(2) == 'tension' else 'tension'}.svg"
    m = re.fullmatch(r'(src/images-web/.+)-([12])\.png', path)
    if m:
        return f"{m.group(1)}-{'2' if m.group(2) == '1' else '1'}.png"
    raise ValueError(f'Origem sem par de quadros conhecido: {path}')


def download(commit, path, cache):
    target = os.path.join(cache, commit, path)
    if not os.path.exists(target):
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with urllib.request.urlopen(RAW.format(commit=commit, path=path), timeout=60) as response:
            data = response.read()
        with open(target, 'wb') as file:
            file.write(data)
    return target


def render_gray(file):
    """Quadro em tons de cinza sobre fundo branco, em alta resolução."""
    if file.endswith('.svg'):
        image = Image.open(io.BytesIO(cairosvg.svg2png(url=file, scale=8))).convert('RGBA')
    else:
        image = Image.open(file).convert('RGBA')
        factor = 2400 / max(image.size)
        if factor > 1:
            image = image.resize((round(image.width * factor), round(image.height * factor)), Image.LANCZOS)
    background = Image.new('RGBA', image.size, (255, 255, 255, 255))
    return Image.alpha_composite(background, image).convert('L')


def content_bbox(gray):
    return gray.point(lambda v: 255 if v < 200 else 0).getbbox()


def place(gray, bbox):
    """Recorta, escala para caber na área segura e centraliza na tela."""
    crop = gray.crop(bbox)
    scale = min(SAFE[0] / crop.width, SAFE[1] / crop.height)
    size = (max(1, round(crop.width * scale)), max(1, round(crop.height * scale)))
    canvas = Image.new('L', CANVAS, 255)
    canvas.paste(crop.resize(size, Image.LANCZOS), ((CANVAS[0] - size[0]) // 2, (CANVAS[1] - size[1]) // 2))
    return canvas


def duotone_palette():
    """Índice 0 = papel (cor de fundo do GIF) ... índice 15 = tinta."""
    levels = [round(255 - i * 255 / (LEVELS - 1)) for i in range(LEVELS)]
    palette = []
    for v in levels:
        palette += [round(INK[c] + (PAPER[c] - INK[c]) * v / 255) for c in range(3)]
    lut = bytes(min(range(LEVELS), key=lambda i: abs(levels[i] - v)) for v in range(256))
    return palette, lut


def to_indexed(gray, palette, lut):
    image = Image.frombytes('P', gray.size, gray.tobytes().translate(lut))
    image.putpalette(palette)
    return image


def main():
    with open(MANIFEST, encoding='utf-8') as file:
        manifest = json.loads('\n'.join(l for l in file.read().splitlines() if not l.strip().startswith('//')))
    palette, lut = duotone_palette()
    cache = os.path.join(tempfile.gettempdir(), 'gymtrack-everkinetic')
    count = 0
    for item in manifest['items']:
        if not item.get('animation'):
            continue
        m = BLOB.match(item.get('sourceUrl', ''))
        if not m:
            sys.exit(f"{item['exerciseKey']}: a animação só é gerada para ilustrações do Everkinetic.")
        commit, first = m.group(1), m.group(2)
        frames = [render_gray(download(commit, p, cache)) for p in (first, other_frame(first))]
        a, b = (content_bbox(f) for f in frames)
        bbox = (min(a[0], b[0]), min(a[1], b[1]), max(a[2], b[2]), max(a[3], b[3]))
        images = [to_indexed(place(f, bbox), palette, lut) for f in frames]
        target = os.path.join(MEDIA, *item['animation'].split('/'))
        images[0].save(target, save_all=True, append_images=images[1:], duration=FRAME_MS, loop=0,
                       optimize=False, disposal=1, background=0)
        count += 1
    print(f'{count} GIFs gerados em {MEDIA}')


if __name__ == '__main__':
    main()
