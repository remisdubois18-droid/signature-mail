#!/usr/bin/env python3
"""Génère l'icône des programmes Windows (console et agent) : une enveloppe et un stylo, bleu #1D5FB0 sur fond blanc.

Usage : python3 tools/make-icon.py [fichier.ico] [aperçu.png]
Par défaut : src/shared/Icons/SignatureManager.ico (icône commitée, référencée par ApplicationIcon des deux projets).

Chaque taille (16, 24, 32, 48, 256) est dessinée à part, en suréchantillonnage x8 puis réduite, pour rester nette dans la
zone de notification (16 et 24 px) comme dans le menu Démarrer. Les petites tailles sont enregistrées en BMP 32 bits (avec
masque), la grande en PNG : format accepté par toutes les versions de Windows depuis Vista et par System.Drawing.Icon.
Dépendance : Pillow (PIL).
"""

import io
import os
import struct
import sys

from PIL import Image, ImageDraw

BLUE = (0x1D, 0x5F, 0xB0, 255)
DARK = (0x12, 0x3F, 0x78, 255)
WHITE = (255, 255, 255, 255)
SIZES = [16, 24, 32, 48, 256]
SCALE = 8


def draw(size):
    """Dessine l'icône pour une taille donnée (coordonnées sur une grille de 32 unités)."""
    big = size * SCALE
    unit = big / 32.0
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    def box(x0, y0, x1, y1):
        return [x0 * unit, y0 * unit, x1 * unit, y1 * unit]

    # Fond blanc arrondi, bord bleu (lisible sur une barre des tâches claire ou sombre).
    border = max(1.0, 1.0 * unit) if size <= 24 else 1.25 * unit
    d.rounded_rectangle(box(0.5, 0.5, 31.5, 31.5), radius=6 * unit, fill=BLUE)
    d.rounded_rectangle([border + 0.5 * unit, border + 0.5 * unit, big - border - 0.5 * unit, big - border - 0.5 * unit],
                        radius=6 * unit - border, fill=WHITE)

    # Enveloppe pleine, rabat en blanc.
    ex0, ey0, ex1, ey1 = 4.5, 9.0, 23.5, 23.0
    d.rounded_rectangle(box(ex0, ey0, ex1, ey1), radius=1.2 * unit, fill=BLUE)
    flap = max(1.6, 2.0 if size >= 48 else 2.4) * unit
    d.line([ex0 * unit + flap * 0.4, ey0 * unit + flap * 0.4, (ex0 + ex1) / 2 * unit, 16.6 * unit,
            ex1 * unit - flap * 0.4, ey0 * unit + flap * 0.4], fill=WHITE, width=int(flap), joint="curve")

    # Stylo en diagonale (pointe en bas à gauche), contour blanc pour le détacher de l'enveloppe.
    tx, ty = 14.5, 28.0  # pointe
    ex, ey = 27.3, 8.2   # extrémité haute
    length = ((ex - tx) ** 2 + (ey - ty) ** 2) ** 0.5
    ux, uy = (ex - tx) / length, (ey - ty) / length
    px, py = -uy, ux
    nib = 4.5

    def pen_shape(half, extra):
        """Contour du stylo : pointe, base de la pointe, corps jusqu'à l'extrémité (élargi de « extra » pour le contour)."""
        t = (tx - ux * extra * 1.6, ty - uy * extra * 1.6)
        b1 = (tx + ux * nib + px * (half + extra), ty + uy * nib + py * (half + extra))
        b2 = (tx + ux * nib - px * (half + extra), ty + uy * nib - py * (half + extra))
        e1 = (ex + ux * extra + px * (half + extra), ey + uy * extra + py * (half + extra))
        e2 = (ex + ux * extra - px * (half + extra), ey + uy * extra - py * (half + extra))
        return [(x * unit, y * unit) for x, y in (t, b1, e1, e2, b2)]

    half = 2.1 if size <= 24 else 1.9
    d.polygon(pen_shape(half, 1.4 if size <= 24 else 1.2), fill=WHITE)
    d.polygon(pen_shape(half, 0.0), fill=DARK)
    if size >= 32:
        # Séparation entre la pointe et le corps.
        cx, cy = tx + ux * nib, ty + uy * nib
        d.line([(cx + px * half) * unit, (cy + py * half) * unit, (cx - px * half) * unit, (cy - py * half) * unit],
               fill=WHITE, width=int(0.7 * unit))

    return img.resize((size, size), Image.LANCZOS)


def bmp_entry(img):
    """Image d'icône au format DIB 32 bits (BGRA, de bas en haut) suivie du masque AND (tout à zéro : l'alpha décide)."""
    w, h = img.size
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = bytearray()
    for y in range(h - 1, -1, -1):
        for x in range(w):
            r, g, b, a = img.getpixel((x, y))
            pixels += bytes((b, g, r, a))
    row = ((w + 31) // 32) * 4
    mask = bytes(row * h)
    return header + bytes(pixels) + mask


def png_entry(img):
    out = io.BytesIO()
    img.save(out, format="PNG", optimize=True)
    return out.getvalue()


def write_ico(path, images):
    entries = [(img, png_entry(img) if img.size[0] >= 256 else bmp_entry(img)) for img in images]
    offset = 6 + 16 * len(entries)
    data = struct.pack("<HHH", 0, 1, len(entries))
    blobs = b""
    for img, blob in entries:
        w, h = img.size
        data += struct.pack("<BBBBHHII", w % 256, h % 256, 0, 0, 1, 32, len(blob), offset + len(blobs))
        blobs += blob
    with open(path, "wb") as f:
        f.write(data + blobs)


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    target = sys.argv[1] if len(sys.argv) > 1 else os.path.join(root, "src", "shared", "Icons", "SignatureManager.ico")
    images = [draw(s) for s in SIZES]
    os.makedirs(os.path.dirname(os.path.abspath(target)), exist_ok=True)
    write_ico(target, images)
    if len(sys.argv) > 2:
        # Aperçu : toutes les tailles côte à côte, sur fond clair puis sombre.
        width = sum(SIZES) + 10 * (len(SIZES) + 1)
        sheet = Image.new("RGBA", (width, 2 * 256 + 30), (240, 240, 240, 255))
        dark = Image.new("RGBA", (width, 256 + 10), (32, 32, 32, 255))
        sheet.paste(dark, (0, 266))
        x = 10
        for img in images:
            sheet.alpha_composite(img, (x, 10))
            sheet.alpha_composite(img, (x, 276))
            x += img.size[0] + 10
        sheet.save(sys.argv[2])
    print("Icône écrite : " + target)


if __name__ == "__main__":
    main()
