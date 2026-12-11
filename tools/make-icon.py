#!/usr/bin/env python3
"""Builds src/AgriMunim.Desktop/Assets/agrimunim.ico from code (stdlib only).

Usage: python tools/make-icon.py [preview.png]
"""
import math
import struct
import sys
import zlib

SIZES = [16, 24, 32, 48, 64, 128, 256]
BRAND_DARK = (0x14, 0x57, 0x2F)
BRAND = (0x1E, 0x7D, 0x46)
WHITE = (0xFF, 0xFF, 0xFF)
SS = 4


def png_bytes(width, height, rgba):
    raw = bytearray()
    stride = width * 4
    for y in range(height):
        raw.append(0)
        raw.extend(rgba[y * stride:(y + 1) * stride])

    def chunk(tag, payload):
        return (struct.pack('>I', len(payload)) + tag + payload
                + struct.pack('>I', zlib.crc32(tag + payload) & 0xFFFFFFFF))

    header = struct.pack('>IIBBBBB', width, height, 8, 6, 0, 0, 0)
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', header)
            + chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b''))


def render(size):
    s = float(size)
    margin = 0.06 * s
    radius = 0.22 * s
    leaf_cx, leaf_cy = 0.5 * s, 0.45 * s
    half_w, half_h = 0.135 * s, 0.235 * s
    circle_r = (half_w * half_w + half_h * half_h) / (2 * half_w)
    circle_dx = circle_r - half_w
    stem_w = max(0.022 * s, 0.55)

    out = bytearray(size * size * 4)
    step = 1.0 / SS
    for py in range(size):
        for px in range(size):
            r = g = b = a = 0.0
            for sy in range(SS):
                for sx in range(SS):
                    x = px + (sx + 0.5) * step
                    y = py + (sy + 0.5) * step

                    # rounded square background
                    cx = min(max(x, margin + radius), s - margin - radius)
                    cy = min(max(y, margin + radius), s - margin - radius)
                    inside = math.hypot(x - cx, y - cy) <= radius
                    if not inside:
                        continue
                    t = (y - margin) / (s - 2 * margin)
                    t = min(max(t, 0.0), 1.0)
                    cr = BRAND_DARK[0] + (BRAND[0] - BRAND_DARK[0]) * t
                    cg = BRAND_DARK[1] + (BRAND[1] - BRAND_DARK[1]) * t
                    cb = BRAND_DARK[2] + (BRAND[2] - BRAND_DARK[2]) * t

                    # leaf: lens of two circles
                    d1 = math.hypot(x - (leaf_cx - circle_dx), y - leaf_cy)
                    d2 = math.hypot(x - (leaf_cx + circle_dx), y - leaf_cy)
                    leaf = d1 <= circle_r and d2 <= circle_r

                    # stem: rounded line down from the leaf tip
                    if not leaf:
                        x1, y1 = leaf_cx, leaf_cy + half_h * 0.55
                        x2, y2 = leaf_cx + 0.10 * s, leaf_cy + half_h + 0.13 * s
                        vx, vy = x2 - x1, y2 - y1
                        seg = vx * vx + vy * vy
                        proj = ((x - x1) * vx + (y - y1) * vy) / seg
                        proj = min(max(proj, 0.0), 1.0)
                        leaf = math.hypot(x - (x1 + vx * proj), y - (y1 + vy * proj)) <= stem_w

                    if leaf:
                        cr, cg, cb = WHITE

                    r += cr
                    g += cg
                    b += cb
                    a += 255.0

            samples = SS * SS
            if a == 0:
                continue
            idx = (py * size + px) * 4
            out[idx:idx + 4] = bytes((int(r * samples / a) if False else int(r / samples),
                                      int(g / samples),
                                      int(b / samples),
                                      int(a / samples)))
    return bytes(out)


def main():
    images = []
    for size in SIZES:
        images.append((size, png_bytes(size, size, render(size))))

    header = struct.pack('<HHH', 0, 1, len(images))
    directory = b''
    offset = len(header) + 16 * len(images)
    body = b''
    for size, data in images:
        dim = 0 if size >= 256 else size
        directory += struct.pack('<BBBBHHII', dim, dim, 0, 0, 1, 32, len(data), offset)
        body += data
        offset += len(data)

    out = 'src/AgriMunim.Desktop/Assets/agrimunim.ico'
    with open(out, 'wb') as handle:
        handle.write(header + directory + body)
    print(f'{out}: {len(header + directory + body)} bytes, sizes {SIZES}')

    if len(sys.argv) > 1:
        big, data = images[-1]
        with open(sys.argv[1], 'wb') as handle:
            handle.write(data)
        print(f'preview: {sys.argv[1]} ({big}x{big})')


if __name__ == '__main__':
    main()
