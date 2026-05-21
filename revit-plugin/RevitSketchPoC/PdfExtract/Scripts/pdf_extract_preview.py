"""
Gera apenas preview PNG de baixa resolução + session.json (sem extração vectorial).

Uso:
  python pdf_extract_preview.py <pdf> <out_dir> <page> [dpi]
"""
import datetime
import json
import os
import sys

import fitz

DEFAULT_DPI = 96


def r(v):
    return round(float(v), 4)


def derotated_size(width, height, rotation):
    rot = int(rotation) % 360
    if rot in (90, 270):
        return r(height), r(width)
    return r(width), r(height)


def main():
    if len(sys.argv) < 4:
        print(
            'Uso: pdf_extract_preview.py <pdf> <out_dir> <page> [dpi]',
            file=sys.stderr,
        )
        sys.exit(2)

    pdf_path = sys.argv[1]
    out_dir = sys.argv[2]
    page_num = int(sys.argv[3])
    dpi = int(sys.argv[4]) if len(sys.argv) > 4 else DEFAULT_DPI

    os.makedirs(out_dir, exist_ok=True)
    preview_dir = os.path.join(out_dir, 'preview')
    os.makedirs(preview_dir, exist_ok=True)

    doc = fitz.open(pdf_path)
    if page_num < 1 or page_num > doc.page_count:
        doc.close()
        raise ValueError('page fora do intervalo')

    page = doc.load_page(page_num - 1)
    rect = page.rect
    width = r(rect.width)
    height = r(rect.height)
    rotation = int(page.rotation)
    dw, dh = derotated_size(width, height, rotation)

    preview_path = os.path.join(preview_dir, 'page.png')
    pix = page.get_pixmap(dpi=dpi, alpha=False)
    pix.save(preview_path)

    session = {
        'schema': 'pdf_extract.session.v1',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'source_pdf': pdf_path,
        'page_number': page_num,
        'preview_dpi': dpi,
        'preview_image': 'preview/page.png',
        'coordinate_space': 'preview_image_normalized',
        'page': {
            'width_pt': width,
            'height_pt': height,
            'rotation_degrees': rotation,
            'derotated_width_pt': dw,
            'derotated_height_pt': dh,
        },
        'preview_size_px': [pix.width, pix.height],
    }

    session_path = os.path.join(out_dir, 'session.json')
    with open(session_path, 'w', encoding='utf-8') as f:
        json.dump(session, f, ensure_ascii=False, indent=2)

    doc.close()
    print(session_path)


if __name__ == '__main__':
    main()
