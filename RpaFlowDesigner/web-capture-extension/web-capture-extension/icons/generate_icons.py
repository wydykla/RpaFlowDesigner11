"""
Generate PNG icons for the Chrome extension using only Python standard library.
Creates a simple camera-capture icon on a blue rounded background.
"""
import struct
import zlib
import os

def create_png(width, height, pixels):
    """Create a PNG file from RGBA pixel data."""
    def make_chunk(chunk_type, data):
        c = chunk_type + data
        crc = struct.pack(">I", zlib.crc32(c) & 0xFFFFFFFF)
        return struct.pack(">I", len(data)) + c + crc

    # PNG signature
    signature = b'\x89PNG\r\n\x1a\n'

    # IHDR chunk
    ihdr_data = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)  # 8-bit RGBA
    ihdr = make_chunk(b'IHDR', ihdr_data)

    # IDAT chunk - pixel data with filter bytes
    raw_data = b''
    for y in range(height):
        raw_data += b'\x00'  # filter: None
        for x in range(width):
            r, g, b, a = pixels[y][x]
            raw_data += struct.pack("BBBB", r, g, b, a)
    compressed = zlib.compress(raw_data)
    idat = make_chunk(b'IDAT', compressed)

    # IEND chunk
    iend = make_chunk(b'IEND', b'')

    return signature + ihdr + idat + iend


def draw_icon(size):
    """Draw a camera-capture icon at the given size."""
    # Create pixel grid (transparent)
    pixels = [[(0, 0, 0, 0)] * size for _ in range(size)]

    # Colors
    bg_r, bg_g, bg_b = 24, 95, 165       # #185FA5 blue
    white = (255, 255, 255, 255)
    light_bg = (230, 241, 251, 255)     # #E6F1FB

    cx, cy = size / 2, size / 2
    radius = size * 0.46  # rounded rect radius

    for y in range(size):
        for x in range(size):
            # Rounded rectangle background
            # Check if inside rounded rect
            margin = size * 0.06
            rx = max(0, margin - x, x - (size - 1 - margin))
            ry = max(0, margin - y, y - (size - 1 - margin))
            corner_r = size * 0.18

            if rx > 0 and ry > 0:
                dist = (rx * rx + ry * ry) ** 0.5
                if dist > corner_r:
                    continue  # transparent (outside rounded corner)
                elif dist > corner_r - 1:
                    # Anti-alias edge
                    alpha = int(255 * (corner_r - dist))
                    pixels[y][x] = (bg_r, bg_g, bg_b, alpha)
                    continue

            # Fill background
            pixels[y][x] = (bg_r, bg_g, bg_b, 255)

    # Draw camera body (white rounded rectangle in center)
    cam_w = size * 0.56
    cam_h = size * 0.42
    cam_x0 = cx - cam_w / 2
    cam_y0 = cy - cam_h / 2 + size * 0.04
    cam_x1 = cam_x0 + cam_w
    cam_y1 = cam_y0 + cam_h
    cam_r = size * 0.06

    # Camera top bump (viewfinder hump)
    hump_w = size * 0.22
    hump_h = size * 0.10
    hump_x0 = cx - hump_w / 2
    hump_y0 = cam_y0 - hump_h

    for y in range(size):
        for x in range(size):
            # Check camera hump
            in_hump = (hump_x0 <= x <= hump_x0 + hump_w and
                       hump_y0 <= y <= cam_y0 + 2)

            # Check camera body with rounded corners
            dx = max(cam_x0 - x, x - cam_x1, 0)
            dy = max(cam_y0 - y, y - cam_y1, 0)
            if dx == 0 and dy == 0:
                in_body = True
            elif dx > 0 and dy > 0:
                in_body = (dx * dx + dy * dy) <= cam_r * cam_r
            else:
                in_body = False

            if in_hump or in_body:
                pixels[y][x] = white

    # Draw lens (circle cutout - blue circle inside white camera)
    lens_cx = cx
    lens_cy = (cam_y0 + cam_y1) / 2
    lens_r = size * 0.13
    lens_r_inner = size * 0.09

    for y in range(size):
        for x in range(size):
            dx = x - lens_cx
            dy = y - lens_cy
            dist = (dx * dx + dy * dy) ** 0.5

            if dist <= lens_r and dist > lens_r - 1:
                # Anti-alias lens edge
                pixels[y][x] = (bg_r, bg_g, bg_b, 255)
            elif dist <= lens_r_inner:
                pixels[y][x] = (bg_r, bg_g, bg_b, 255)
            elif dist <= lens_r:
                pixels[y][x] = (bg_r, bg_g, bg_b, 255)

    return pixels


def main():
    icon_dir = os.path.dirname(os.path.abspath(__file__))

    for size in [16, 48, 128]:
        pixels = draw_icon(size)
        png_data = create_png(size, size, pixels)
        filepath = os.path.join(icon_dir, f"icon{size}.png")
        with open(filepath, "wb") as f:
            f.write(png_data)
        print(f"Generated: icon{size}.png ({len(png_data)} bytes)")

    print("All icons generated successfully.")


if __name__ == "__main__":
    main()
