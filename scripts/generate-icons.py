#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
生成四端局域网媒体控制器高清应用图标（Dinggao 光学留白 + 液态玻璃钴蓝风格）：
- assets/icon-1024.png, icon-512.png, icon-192.png, icon-64.png
- Windows .ico (assets/app.ico: 16/32/48/256)
- macOS .icns (assets/AppIcon.icns: ic07 128, ic08 256, ic09 512, ic10 1024)
- Android mipmap-xxhdpi (192x192) & mipmap-xxxhdpi (512x512)
- iOS Assets.xcassets/AppIcon.appiconset/icon-1024.png (1024x1024 全铺无透明)
"""

import os
import math
import struct
import zlib

BASE_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS_DIR = os.path.join(BASE_DIR, "assets")
ANDROID_XXHDPI_DIR = os.path.join(BASE_DIR, "android", "app", "src", "main", "res", "mipmap-xxhdpi")
ANDROID_XXXHDPI_DIR = os.path.join(BASE_DIR, "android", "app", "src", "main", "res", "mipmap-xxxhdpi")
IOS_ICON_DIR = os.path.join(BASE_DIR, "ios", "LanMediaController", "Assets.xcassets", "AppIcon.appiconset")

for d in (ASSETS_DIR, ANDROID_XXHDPI_DIR, ANDROID_XXXHDPI_DIR, IOS_ICON_DIR):
    os.makedirs(d, exist_ok=True)


def encode_png(width, height, rgba_bytes):
    def make_chunk(chunk_type, data):
        chunk = struct.pack(">I", len(data)) + chunk_type + data
        crc = zlib.crc32(chunk_type + data) & 0xFFFFFFFF
        return chunk + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    raw_rows = bytearray()
    stride = width * 4
    for y in range(height):
        raw_rows.append(0)
        raw_rows.extend(rgba_bytes[y * stride : (y + 1) * stride])

    idat = zlib.compress(bytes(raw_rows), 9)
    return (
        b"\x89PNG\r\n\x1a\n"
        + make_chunk(b"IHDR", ihdr)
        + make_chunk(b"IDAT", idat)
        + make_chunk(b"IEND", b"")
    )


def clamp(v, lo=0.0, hi=1.0):
    if v < lo:
        return lo
    if v > hi:
        return hi
    return v


def smoothstep(edge0, edge1, x):
    t = clamp((x - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def mix3(a, b, t):
    inv = 1.0 - t
    return (
        a[0] * inv + b[0] * t,
        a[1] * inv + b[1] * t,
        a[2] * inv + b[2] * t,
    )


def blend_rgba_over(dst, fg_rgb, alpha):
    if alpha <= 0.0:
        return dst
    if alpha >= 1.0:
        return fg_rgb
    inv = 1.0 - alpha
    return (
        dst[0] * inv + fg_rgb[0] * alpha,
        dst[1] * inv + fg_rgb[1] * alpha,
        dst[2] * inv + fg_rgb[2] * alpha,
    )


def point_in_triangle_sdf(px, py, ax, ay, bx, by, cx, cy):
    def edge_dist(x1, y1, x2, y2):
        dx = x2 - x1
        dy = y2 - y1
        l2 = dx * dx + dy * dy
        t = ((px - x1) * dx + (py - y1) * dy) / l2
        if t < 0.0:
            t = 0.0
        elif t > 1.0:
            t = 1.0
        ex = x1 + t * dx - px
        ey = y1 + t * dy - py
        return math.hypot(ex, ey)

    d = min(edge_dist(ax, ay, bx, by), edge_dist(bx, by, cx, cy), edge_dist(cx, cy, ax, ay))
    c1 = (bx - ax) * (py - ay) - (by - ay) * (px - ax)
    c2 = (cx - bx) * (py - by) - (cy - by) * (px - bx)
    c3 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx)
    inside = (c1 >= 0.0 and c2 >= 0.0 and c3 >= 0.0) or (c1 <= 0.0 and c2 <= 0.0 and c3 <= 0.0)
    return -d if inside else d


def squircle_sdf(nx, ny, radius=0.89, p=4.6):
    ax = abs(nx)
    ay = abs(ny)
    # Approximate Euclidean SDF for superellipse |x|^p + |y|^p = R^p
    val = (ax ** p + ay ** p) ** (1.0 / p)
    return val - radius


def render_icon_rgba(size, squircle=True):
    buf = bytearray(size * size * 4)
    aa = 2.0 / size
    inv_size = 2.0 / size

    # Precompute 36 radial dial ticks (every 3rd tick longer & stronger: rhythmic hierarchy)
    num_ticks = 36
    tick_step = (2.0 * math.pi) / num_ticks
    ticks_meta = []
    for i in range(num_ticks):
        ang = -math.pi / 2.0 + i * tick_step  # 0 at 12 o'clock
        is_major = (i % 3 == 0)
        # Highlight a crisp upper-right arc (ticks 1..9, i.e., 10°..90° clockwise from top)
        # representing wireless LAN transmission pulse
        arc_dist = abs(i - 4.5)
        is_accent = (1 <= i <= 8)
        accent_strength = clamp(1.0 - arc_dist / 4.2) if is_accent else 0.0
        ticks_meta.append((math.cos(ang), math.sin(ang), is_major, accent_strength))

    # Play triangle geometry (optically balanced inside sphere)
    tri_ax, tri_ay = -0.115, -0.155
    tri_bx, tri_by = -0.115, 0.155
    tri_cx, tri_cy = 0.175, 0.0
    tri_round = 0.034

    # Scale inner motif slightly larger for full-bleed iOS icon
    motif_scale = 1.0 if squircle else 0.92

    for y in range(size):
        ny_raw = (y + 0.5) * inv_size - 1.0
        row_offset = y * size * 4
        for x in range(size):
            nx_raw = (x + 0.5) * inv_size - 1.0

            if squircle:
                d_sq = squircle_sdf(nx_raw, ny_raw, 0.885, 4.6)
                bg_alpha = clamp(0.5 - d_sq / (aa * 1.1))
                if bg_alpha <= 0.0:
                    # Subtle ambient drop shadow just outside bottom of squircle
                    d_sh = squircle_sdf(nx_raw, ny_raw - 0.025, 0.885, 4.6)
                    if d_sh < 0.07:
                        sh_a = (1.0 - smoothstep(0.0, 0.07, max(0.0, d_sh))) * 0.10
                        idx = row_offset + x * 4
                        buf[idx] = 15
                        buf[idx + 1] = 28
                        buf[idx + 2] = 56
                        buf[idx + 3] = int(sh_a * 255)
                    continue
            else:
                d_sq = -1.0
                bg_alpha = 1.0

            # Normalized coordinates for the inner precision instrument
            nx = nx_raw * motif_scale
            ny = ny_raw * motif_scale
            r = math.hypot(nx, ny)

            # 1. Pure Porcelain / Cool Alabaster Stage (#FFFFFF -> #F1F6FC)
            t_bg = clamp((ny_raw + 1.0) * 0.5)
            col = mix3((255.0, 255.0, 255.0), (240.0, 245.0, 252.0), t_bg)

            # Ultra-subtle radial daylight lift in center
            center_lift = clamp(1.0 - r / 1.1) ** 2
            col = blend_rgba_over(col, (255.0, 255.0, 255.0), center_lift * 0.45)

            # 2. Precision Recessed Acoustic Dial Ring (r = 0.57 .. 0.74)
            if 0.52 < r < 0.78:
                # Thin hairline dial perimeter circles
                d_ring_outer = abs(r - 0.735) - 0.0045
                ring_a = clamp(0.5 - d_ring_outer / aa) * 0.45
                if ring_a > 0.0:
                    col = blend_rgba_over(col, (203.0, 213.0, 225.0), ring_a)

                # Nearest radial tick mark
                ang = math.atan2(ny, nx)
                rel = (ang + math.pi / 2.0) % (2.0 * math.pi)
                idx_tick = int(round(rel / tick_step)) % num_ticks
                tc, ts, is_major, accent_str = ticks_meta[idx_tick]
                # Project point onto tick ray (along_r, perp_d)
                along = nx * tc + ny * ts
                perp = abs(-nx * ts + ny * tc)

                r_in = 0.605 if is_major else 0.642
                r_out = 0.710 if is_major else 0.695
                half_w = 0.0115 if is_major else 0.0075

                # Capsule distance to tick segment
                clamped_along = clamp(along, r_in, r_out)
                d_tick = math.hypot(along - clamped_along, perp) - half_w
                tick_a = clamp(0.5 - d_tick / aa)
                if tick_a > 0.0:
                    if accent_str > 0.0:
                        t_col = mix3((118.0, 178.0, 255.0), (20.0, 108.0, 250.0), accent_str)
                        col = blend_rgba_over(col, t_col, tick_a * (0.72 + 0.28 * accent_str))
                    else:
                        t_col = (140.0, 155.0, 174.0) if is_major else (196.0, 206.0, 219.0)
                        col = blend_rgba_over(col, t_col, tick_a * (0.90 if is_major else 0.80))

            # 3. Two-Layer Transmitted Glass Shadow (Neutral ambient + Cool Ice-Blue caustic)
            # Layer A: soft neutral ambient shadow
            r_amb = math.hypot(nx, ny - 0.075)
            if r_amb < 0.62:
                amb_a = (1.0 - smoothstep(0.30, 0.62, r_amb)) ** 1.8 * 0.11
                col = blend_rgba_over(col, (15.0, 23.0, 42.0), amb_a)

            # Layer B: signature Dinggao cool ice-cobalt transmitted glow underneath lens
            r_caustic = math.hypot(nx - 0.015, ny - 0.135)
            if r_caustic < 0.66:
                caustic_a = (1.0 - smoothstep(0.24, 0.66, r_caustic)) ** 1.7 * 0.32
                col = blend_rgba_over(col, (34.0, 142.0, 255.0), caustic_a)

            # 4. Optical Liquid-Glass Cobalt Lens Disc (r = 0.455)
            disc_r = 0.455
            d_disc = r - disc_r
            disc_a = clamp(0.5 - d_disc / aa)
            if disc_a > 0.0:
                # Main cobalt optical gradient (top-left bright sky -> center vivid cobalt -> bottom-right deep royal)
                t_disc = clamp((nx * 0.65 + ny * 0.85 + 0.62) / 1.24)
                if t_disc < 0.48:
                    lens_col = mix3((112.0, 202.0, 255.0), (26.0, 128.0, 255.0), t_disc / 0.48)
                else:
                    lens_col = mix3((26.0, 128.0, 255.0), (11.0, 72.0, 218.0), (t_disc - 0.48) / 0.52)

                # Inner convex spherical depth darkening near center-right & brightening near rim
                norm_r = clamp(r / disc_r)
                fresnel = smoothstep(0.62, 1.0, norm_r)

                # Top-left crystalline liquid-glass curved arc sheen (clean optical refraction, not a blurry blob)
                arc_dist = abs(r - 0.365)
                arc_ang_align = smoothstep(0.15, 0.92, clamp((-nx * 0.65 - ny * 0.76) / max(r, 1e-5)))
                spec_arc = (1.0 - smoothstep(0.0, 0.095, arc_dist)) * arc_ang_align * 0.34
                # Very gentle broad daylight sheen across upper hemisphere
                upper_sheen = smoothstep(0.15, -0.45, ny) * 0.12
                lens_col = blend_rgba_over(lens_col, (255.0, 255.0, 255.0), spec_arc + upper_sheen)

                # Bottom-right refracted internal ice-cyan caustic crescent (real optical lens edge)
                dir_br = clamp((nx * 0.6 + ny * 0.8) / disc_r)
                bounce = fresnel * smoothstep(0.10, 0.95, dir_br) * 0.66
                lens_col = blend_rgba_over(lens_col, (175.0, 238.0, 255.0), bounce)

                # Razor-clean optical glass rim highlight + subtle ice dispersion
                rim_band = smoothstep(0.89, 0.975, norm_r) * (1.0 - smoothstep(0.975, 1.015, norm_r))
                dir_tl = clamp((-nx * 0.65 - ny * 0.75) / disc_r)
                rim_col = mix3((148.0, 222.0, 255.0), (255.0, 255.0, 255.0), smoothstep(-0.25, 0.85, dir_tl))
                lens_col = blend_rgba_over(lens_col, rim_col, rim_band * 0.82)

                # Crisp micro-refraction ring just inside outer edge
                inner_rim = smoothstep(0.84, 0.90, norm_r) * (1.0 - smoothstep(0.90, 0.94, norm_r))
                lens_col = blend_rgba_over(lens_col, (12.0, 62.0, 190.0), inner_rim * 0.16)

                # Subtle shadow directly beneath play triangle for tactile depth
                tri_sh_sdf = point_in_triangle_sdf(
                    nx, ny - 0.022,
                    tri_ax, tri_ay,
                    tri_bx, tri_by,
                    tri_cx, tri_cy,
                ) - (tri_round + 0.012)
                if tri_sh_sdf < 0.05:
                    tsh_a = (1.0 - smoothstep(-0.02, 0.05, tri_sh_sdf)) * 0.24
                    lens_col = blend_rgba_over(lens_col, (6.0, 40.0, 140.0), tsh_a)

                # Pure crisp rounded white Play glyph
                tri_sdf = point_in_triangle_sdf(
                    nx, ny,
                    tri_ax, tri_ay,
                    tri_bx, tri_by,
                    tri_cx, tri_cy,
                ) - tri_round
                tri_a = clamp(0.5 - tri_sdf / aa)
                if tri_a > 0.0:
                    # Delicate cool-white top-to-bottom sheen on the glyph
                    glyph_col = mix3((255.0, 255.0, 255.0), (235.0, 245.0, 255.0), clamp((ny + 0.18) / 0.36))
                    lens_col = blend_rgba_over(lens_col, glyph_col, tri_a)

                col = blend_rgba_over(col, lens_col, disc_a)

            # 5. Smooth Continuous Hairline Outer Bevel on Squircle Edge
            if squircle and d_sq > -0.022:
                edge_a = smoothstep(-0.022, -0.003, d_sq) * 0.60
                rim_tint = mix3((234.0, 241.0, 250.0), (208.0, 220.0, 236.0), clamp((ny_raw + 0.8) / 1.6))
                col = blend_rgba_over(col, rim_tint, edge_a)

            idx = row_offset + x * 4
            buf[idx] = int(clamp(col[0], 0.0, 255.0))
            buf[idx + 1] = int(clamp(col[1], 0.0, 255.0))
            buf[idx + 2] = int(clamp(col[2], 0.0, 255.0))
            buf[idx + 3] = int(bg_alpha * 255.0)

    return bytes(buf)


def downsample_box(src_rgba, src_size, dst_size):
    """High-quality area-averaging downsample (premultiplied alpha) for crisp small icons."""
    if src_size == dst_size:
        return src_rgba
    out = bytearray(dst_size * dst_size * 4)
    scale = src_size / dst_size
    for dy in range(dst_size):
        sy0 = int(dy * scale)
        sy1 = max(sy0 + 1, int((dy + 1) * scale))
        for dx in range(dst_size):
            sx0 = int(dx * scale)
            sx1 = max(sx0 + 1, int((dx + 1) * scale))
            r_sum = g_sum = b_sum = a_sum = 0.0
            count = 0
            for sy in range(sy0, min(sy1, src_size)):
                row = sy * src_size * 4
                for sx in range(sx0, min(sx1, src_size)):
                    idx = row + sx * 4
                    a = src_rgba[idx + 3] / 255.0
                    r_sum += src_rgba[idx] * a
                    g_sum += src_rgba[idx + 1] * a
                    b_sum += src_rgba[idx + 2] * a
                    a_sum += a
                    count += 1
            out_idx = (dy * dst_size + dx) * 4
            if a_sum > 1e-6:
                out[out_idx] = int(clamp(r_sum / a_sum, 0.0, 255.0))
                out[out_idx + 1] = int(clamp(g_sum / a_sum, 0.0, 255.0))
                out[out_idx + 2] = int(clamp(b_sum / a_sum, 0.0, 255.0))
                out[out_idx + 3] = int(clamp((a_sum / count) * 255.0, 0.0, 255.0))
    return bytes(out)


def build_ico(png_map, out_ico_path):
    sizes = [16, 32, 48, 256]
    entries = []
    data_blobs = []
    offset = 6 + len(sizes) * 16

    for s in sizes:
        png_data = png_map[s]
        w_byte = 0 if s == 256 else s
        h_byte = 0 if s == 256 else s
        entry = struct.pack("<BBBBHHII", w_byte, h_byte, 0, 0, 1, 32, len(png_data), offset)
        entries.append(entry)
        data_blobs.append(png_data)
        offset += len(png_data)

    with open(out_ico_path, "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(sizes)))
        for e in entries:
            f.write(e)
        for b in data_blobs:
            f.write(b)


def build_icns(png_map, out_icns_path):
    # Apple ICNS PNG chunks: ic07 (128), ic08 (256), ic09 (512), ic10 (1024)
    chunks = []
    for ostype, s in ((b"ic07", 128), (b"ic08", 256), (b"ic09", 512), (b"ic10", 1024)):
        pdata = png_map[s]
        chunks.append(ostype + struct.pack(">I", 8 + len(pdata)) + pdata)

    body = b"".join(chunks)
    with open(out_icns_path, "wb") as f:
        f.write(b"icns" + struct.pack(">I", 8 + len(body)) + body)


if __name__ == "__main__":
    print("Rendering 1024x1024 squircle master icon...")
    master_sq = render_icon_rgba(1024, squircle=True)

    print("Rendering 1024x1024 full-bleed iOS icon...")
    master_ios = render_icon_rgba(1024, squircle=False)

    png_map = {1024: encode_png(1024, 1024, master_sq)}
    for sz in (512, 256, 192, 128, 64, 48, 32, 16):
        down = downsample_box(master_sq, 1024, sz)
        png_map[sz] = encode_png(sz, sz, down)

    ios_png = encode_png(1024, 1024, master_ios)

    # Save assets PNGs
    for sz in (1024, 512, 192, 64):
        with open(os.path.join(ASSETS_DIR, f"icon-{sz}.png"), "wb") as f:
            f.write(png_map[sz])

    # Save Windows .ico & macOS .icns
    ico_path = os.path.join(ASSETS_DIR, "app.ico")
    build_ico(png_map, ico_path)

    icns_path = os.path.join(ASSETS_DIR, "AppIcon.icns")
    build_icns(png_map, icns_path)

    # Save Android launcher icons
    android_192 = os.path.join(ANDROID_XXHDPI_DIR, "ic_launcher.png")
    android_512 = os.path.join(ANDROID_XXXHDPI_DIR, "ic_launcher.png")
    with open(android_192, "wb") as f:
        f.write(png_map[192])
    with open(android_512, "wb") as f:
        f.write(png_map[512])

    # Save iOS AppIcon (1024x1024 opaque full-bleed)
    ios_1024 = os.path.join(IOS_ICON_DIR, "icon-1024.png")
    with open(ios_1024, "wb") as f:
        f.write(ios_png)

    print("Generated all icons successfully:")
    print(" -", ico_path)
    print(" -", icns_path)
    print(" -", android_192)
    print(" -", android_512)
    print(" -", ios_1024)
