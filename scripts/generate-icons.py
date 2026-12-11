#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
生成四端局域网媒体控制器全新创意图标（Warm Listening Room · 黑胶唱盘 + 陶土红唱片标 + 金属唱臂）：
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


def smoothstep(e0, e1, x):
    t = clamp((x - e0) / (e1 - e0))
    return t * t * (3.0 - 2.0 * t)


def mix3(a, b, t):
    inv = 1.0 - t
    return (a[0] * inv + b[0] * t, a[1] * inv + b[1] * t, a[2] * inv + b[2] * t)


def over(dst, fg, alpha):
    if alpha <= 0.0:
        return dst
    if alpha >= 1.0:
        return fg
    inv = 1.0 - alpha
    return (dst[0] * inv + fg[0] * alpha, dst[1] * inv + fg[1] * alpha, dst[2] * inv + fg[2] * alpha)


def squircle_sdf(nx, ny, radius=0.885, p=4.6):
    return (abs(nx) ** p + abs(ny) ** p) ** (1.0 / p) - radius


def capsule_sdf(px, py, ax, ay, bx, by, r):
    pax, pay = px - ax, py - ay
    bax, bay = bx - ax, by - ay
    h = clamp((pax * bax + pay * bay) / (bax * bax + bay * bay))
    return math.hypot(pax - bax * h, pay - bay * h) - r


def box_rot_sdf(px, py, cx, cy, angle, hx, hy, corner=0.02):
    dx, dy = px - cx, py - cy
    ca, sa = math.cos(-angle), math.sin(-angle)
    rx = abs(dx * ca - dy * sa) - (hx - corner)
    ry = abs(dx * sa + dy * ca) - (hy - corner)
    return math.hypot(max(rx, 0.0), max(ry, 0.0)) + min(max(rx, ry), 0.0) - corner


def render_turntable_icon(size, squircle=True):
    buf = bytearray(size * size * 4)
    aa = 2.0 / size
    inv_size = 2.0 / size
    scale = 1.0 if squircle else 0.90

    # Vinyl center shifted slightly left-down so the top-right articulated tonearm has generous balance
    vcx, vcy = -0.075, 0.035
    vinyl_r = 0.615
    label_r = 0.255

    # Tonearm pivot (top-right corner) & elbow & stylus tip landing right on vinyl grooves
    piv_x, piv_y = 0.565, -0.525
    elb_x, elb_y = 0.525, 0.085
    tip_x, tip_y = 0.315, 0.295
    head_angle = math.atan2(tip_y - elb_y, tip_x - elb_x)

    for y in range(size):
        ny_raw = (y + 0.5) * inv_size - 1.0
        row_off = y * size * 4
        for x in range(size):
            nx_raw = (x + 0.5) * inv_size - 1.0

            if squircle:
                d_sq = squircle_sdf(nx_raw, ny_raw, 0.885, 4.6)
                bg_alpha = clamp(0.5 - d_sq / (aa * 1.1))
                if bg_alpha <= 0.0:
                    d_sh = squircle_sdf(nx_raw, ny_raw - 0.025, 0.885, 4.6)
                    if d_sh < 0.065:
                        sh_a = (1.0 - smoothstep(0.0, 0.065, max(0.0, d_sh))) * 0.12
                        idx = row_off + x * 4
                        buf[idx] = 28
                        buf[idx + 1] = 23
                        buf[idx + 2] = 19
                        buf[idx + 3] = int(sh_a * 255)
                    continue
            else:
                d_sq = -1.0
                bg_alpha = 1.0

            nx = nx_raw * scale
            ny = ny_raw * scale

            # 1. Warm Ivory Rag Paper Plinth (#FCF9F2 -> #EFE7D8)
            t_bg = clamp((ny_raw + 1.0) * 0.5)
            col = mix3((252.0, 249.0, 242.0), (239.0, 231.0, 216.0), t_bg)

            # Subtle recessed machined platter well ring around vinyl
            vdx, vdy = nx - vcx, ny - vcy
            vr = math.hypot(vdx, vdy)
            d_well = vr - (vinyl_r + 0.048)
            well_a = clamp(0.5 - d_well / aa)
            if well_a > 0.0:
                col = over(col, (226.0, 217.0, 201.0), well_a * 0.55)

            # Soft shadow beneath vinyl platter
            vr_sh = math.hypot(nx - vcx, ny - (vcy + 0.045))
            if vr_sh < vinyl_r + 0.14:
                sh_a = (1.0 - smoothstep(vinyl_r - 0.06, vinyl_r + 0.14, vr_sh)) ** 1.7 * 0.24
                col = over(col, (26.0, 21.0, 17.0), sh_a)

            # 2. Matte Charcoal-Espresso Vinyl Record Platter
            d_vinyl = vr - vinyl_r
            vinyl_a = clamp(0.5 - d_vinyl / aa)
            if vinyl_a > 0.0:
                # Base dark espresso vinyl
                v_col = mix3((43.0, 39.0, 36.0), (22.0, 20.0, 18.0), clamp((vdx + vdy + 0.8) / 1.6))

                # Engraved concentric micro-grooves (r between label_r + 0.04 and vinyl_r - 0.03)
                if label_r + 0.04 < vr < vinyl_r - 0.025:
                    groove = 0.5 + 0.5 * math.sin(vr * 165.0)
                    v_col = over(v_col, (66.0, 61.0, 56.0), groove * 0.24)
                    # Track break subtle darker rings
                    if abs(vr - 0.415) < 0.010 or abs(vr - 0.525) < 0.008:
                        v_col = over(v_col, (14.0, 12.0, 11.0), 0.55)

                # Signature anisotropic diagonal vinyl light sheen (bow-tie reflection!)
                ang = math.atan2(vdy, vdx)
                sheen_ang = math.cos(2.0 * (ang + math.pi * 0.26))
                sheen = smoothstep(0.35, 1.0, sheen_ang) * smoothstep(label_r + 0.02, label_r + 0.12, vr)
                v_col = over(v_col, (255.0, 246.0, 232.0), sheen * 0.16)

                # Crisp machined outer edge rim highlight on vinyl
                rim = smoothstep(vinyl_r - 0.024, vinyl_r - 0.005, vr)
                v_col = over(v_col, (98.0, 90.0, 82.0), rim * 0.45)

                # 3. Terracotta Coral Center Record Label (#EA7A52 -> #C44E28)
                d_label = vr - label_r
                label_a = clamp(0.5 - d_label / aa)
                if label_a > 0.0:
                    tl = clamp((vdx * 0.5 + vdy * 0.8 + label_r) / (2.0 * label_r))
                    l_col = mix3((238.0, 126.0, 84.0), (196.0, 76.0, 39.0), tl)

                    # Fine warm-cream circular typography-style ring printed on label
                    d_lring = abs(vr - 0.175) - 0.008
                    lring_a = clamp(0.5 - d_lring / aa) * 0.45
                    l_col = over(l_col, (252.0, 245.0, 234.0), lring_a)

                    # Subtle top-half botanical sage accent band on label for boutique edition feel
                    if vdy < -0.055 and vr > 0.095 and vr < 0.215:
                        band_a = smoothstep(-0.055, -0.075, vdy) * 0.22
                        l_col = over(l_col, (255.0, 235.0, 212.0), band_a)

                    v_col = over(v_col, l_col, label_a)

                # 4. Warm Ivory Center Spindle Cap & Pin
                d_spindle_ring = vr - 0.068
                sr_a = clamp(0.5 - d_spindle_ring / aa)
                if sr_a > 0.0:
                    v_col = over(v_col, (250.0, 245.0, 236.0), sr_a)
                d_pin = vr - 0.032
                pin_a = clamp(0.5 - d_pin / aa)
                if pin_a > 0.0:
                    v_col = over(v_col, (48.0, 43.0, 39.0), pin_a)

                col = over(col, v_col, vinyl_a)

            # 5. Botanical Sage Subtle Wireless Broadcast Indicator Dot (bottom-right plinth corner)
            d_led = math.hypot(nx - 0.62, ny - 0.60) - 0.052
            led_a = clamp(0.5 - d_led / aa)
            if led_a > 0.0:
                led_col = mix3((112.0, 178.0, 134.0), (66.0, 128.0, 90.0), clamp((ny - 0.55) / 0.10))
                col = over(col, led_col, led_a)

            # 6. Articulated Brushed Champagne/Silver Tonearm (cast shadow + arm + headshell + pivot)
            d_arm1_sh = capsule_sdf(nx, ny - 0.032, piv_x, piv_y, elb_x, elb_y, 0.030)
            d_arm2_sh = capsule_sdf(nx, ny - 0.032, elb_x, elb_y, tip_x, tip_y, 0.028)
            d_head_sh = box_rot_sdf(nx, ny - 0.035, tip_x, tip_y, head_angle, 0.095, 0.052, 0.022)
            d_tone_sh = min(d_arm1_sh, d_arm2_sh, d_head_sh)
            if d_tone_sh < 0.06:
                tsh_a = (1.0 - smoothstep(-0.01, 0.06, d_tone_sh)) * 0.24
                col = over(col, (22.0, 18.0, 15.0), tsh_a)

            # Tonearm rod segments
            d_arm1 = capsule_sdf(nx, ny, piv_x, piv_y, elb_x, elb_y, 0.027)
            d_arm2 = capsule_sdf(nx, ny, elb_x, elb_y, tip_x, tip_y, 0.025)
            d_arm = min(d_arm1, d_arm2)
            arm_a = clamp(0.5 - d_arm / aa)
            if arm_a > 0.0:
                arm_col = mix3((246.0, 242.0, 234.0), (194.0, 185.0, 170.0), clamp((nx - 0.25) / 0.45))
                col = over(col, arm_col, arm_a)

            # Sculpted Cartridge Headshell
            d_head = box_rot_sdf(nx, ny, tip_x, tip_y, head_angle, 0.092, 0.050, 0.022)
            head_a = clamp(0.5 - d_head / aa)
            if head_a > 0.0:
                h_col = mix3((252.0, 248.0, 241.0), (214.0, 206.0, 192.0), clamp((ny - tip_y + 0.06) / 0.12))
                col = over(col, h_col, head_a)

            # Brushed Tonearm Gimbal Pivot Base (top-right)
            piv_r = math.hypot(nx - piv_x, ny - piv_y)
            d_piv_outer = piv_r - 0.135
            po_a = clamp(0.5 - d_piv_outer / aa)
            if po_a > 0.0:
                p_col = mix3((248.0, 244.0, 236.0), (206.0, 198.0, 184.0), clamp((ny - piv_y + 0.13) / 0.26))
                col = over(col, p_col, po_a)
                # Inner dark gimbal ring
                d_piv_ring = abs(piv_r - 0.088) - 0.008
                pr_a = clamp(0.5 - d_piv_ring / aa) * 0.40
                col = over(col, (122.0, 114.0, 102.0), pr_a)
                # Center pivot screw dot
                d_piv_dot = piv_r - 0.044
                pd_a = clamp(0.5 - d_piv_dot / aa)
                col = over(col, (217.0, 101.0, 59.0), pd_a)

            # 7. Subtle Warm Paper Outer Bevel on Squircle Edge
            if squircle and d_sq > -0.024:
                edge_a = smoothstep(-0.024, -0.003, d_sq) * 0.65
                rim_tint = mix3((255.0, 253.0, 248.0), (206.0, 196.0, 180.0), clamp((ny_raw + 0.8) / 1.6))
                col = over(col, rim_tint, edge_a)

            idx = row_off + x * 4
            buf[idx] = int(clamp(col[0], 0.0, 255.0))
            buf[idx + 1] = int(clamp(col[1], 0.0, 255.0))
            buf[idx + 2] = int(clamp(col[2], 0.0, 255.0))
            buf[idx + 3] = int(bg_alpha * 255.0)

    return bytes(buf)


def downsample_box(src_rgba, src_size, dst_size):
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
        entries.append(struct.pack("<BBBBHHII", w_byte, h_byte, 0, 0, 1, 32, len(png_data), offset))
        data_blobs.append(png_data)
        offset += len(png_data)
    with open(out_ico_path, "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(sizes)))
        for e in entries:
            f.write(e)
        for b in data_blobs:
            f.write(b)


def build_icns(png_map, out_icns_path):
    chunks = []
    for ostype, s in ((b"ic07", 128), (b"ic08", 256), (b"ic09", 512), (b"ic10", 1024)):
        pdata = png_map[s]
        chunks.append(ostype + struct.pack(">I", 8 + len(pdata)) + pdata)
    body = b"".join(chunks)
    with open(out_icns_path, "wb") as f:
        f.write(b"icns" + struct.pack(">I", 8 + len(body)) + body)


if __name__ == "__main__":
    print("Rendering 1024x1024 warm turntable squircle icon...")
    master_sq = render_turntable_icon(1024, squircle=True)

    print("Rendering 1024x1024 full-bleed iOS turntable icon...")
    master_ios = render_turntable_icon(1024, squircle=False)

    png_map = {1024: encode_png(1024, 1024, master_sq)}
    for sz in (512, 256, 192, 128, 64, 48, 32, 16):
        png_map[sz] = encode_png(sz, sz, downsample_box(master_sq, 1024, sz))

    ios_png = encode_png(1024, 1024, master_ios)

    for sz in (1024, 512, 192, 64):
        with open(os.path.join(ASSETS_DIR, f"icon-{sz}.png"), "wb") as f:
            f.write(png_map[sz])

    ico_path = os.path.join(ASSETS_DIR, "app.ico")
    build_ico(png_map, ico_path)

    icns_path = os.path.join(ASSETS_DIR, "AppIcon.icns")
    build_icns(png_map, icns_path)

    with open(os.path.join(ANDROID_XXHDPI_DIR, "ic_launcher.png"), "wb") as f:
        f.write(png_map[192])
    with open(os.path.join(ANDROID_XXXHDPI_DIR, "ic_launcher.png"), "wb") as f:
        f.write(png_map[512])
    with open(os.path.join(IOS_ICON_DIR, "icon-1024.png"), "wb") as f:
        f.write(ios_png)

    print("Generated all Warm Listening Room turntable icons successfully.")
