"""
PdfPlantaLlm — export zonas alta resolução + paleta + geometria OpenCV.

Uso:
  python pdf_planta_analyze.py export_zones <output_root> <request_json> [dpi]
  python pdf_planta_analyze.py palette <output_root>
  python pdf_planta_analyze.py geometry <output_root>
"""
from __future__ import annotations

import datetime
import json
import math
import os
import sys
from collections import defaultdict

try:
    import fitz
except ImportError:
    fitz = None

try:
    import cv2
    import numpy as np
except ImportError:
    cv2 = None
    np = None

WHITE_THRESHOLD = 248
MIN_PIXEL_SAMPLES = 80
PIXEL_SAMPLE_STEP = 2
RGB_TOLERANCE_DEFAULT = 32
MIN_PILAR_AREA_PX = 25
MAX_PILAR_AREA_RATIO = 0.002
MIN_LAJE_AREA_RATIO = 0.001
DEFAULT_ZONE_EXPORT_DPI = 96
MAX_PIXMAP_SIDE_PX = 16384


def r(v):
    return round(float(v), 4)


def rgb_to_hex(rgb):
    return '{:02X}{:02X}{:02X}'.format(int(rgb[0]), int(rgb[1]), int(rgb[2]))


def clamp01(v):
    return max(0.0, min(1.0, float(v)))


def load_json(path):
    with open(path, 'r', encoding='utf-8') as f:
        return json.load(f)


def write_json(path, obj):
    os.makedirs(os.path.dirname(path) or '.', exist_ok=True)
    with open(path, 'w', encoding='utf-8') as f:
        json.dump(obj, f, indent=2, ensure_ascii=False)


def read_zones(output_root):
    zones_path = os.path.join(output_root, 'pdf_planta_llm_zones.json')
    if not os.path.isfile(zones_path):
        raise FileNotFoundError('pdf_planta_llm_zones.json em falta — exporta as zonas primeiro.')
    doc = load_json(zones_path)
    planta = None
    for z in doc.get('zones', []):
        if z.get('id') == 'planta':
            planta = z
            break
    if planta is None:
        raise ValueError('Zona planta não encontrada.')
    return doc, planta


def norm_bbox_to_px(bbox_norm, w, h):
    x0 = int(math.floor(clamp01(bbox_norm[0]) * w))
    y0 = int(math.floor(clamp01(bbox_norm[1]) * h))
    x1 = int(math.ceil(clamp01(bbox_norm[2]) * w))
    y1 = int(math.ceil(clamp01(bbox_norm[3]) * h))
    x1 = max(x1, x0 + 1)
    y1 = max(y1, y0 + 1)
    return x0, y0, min(x1, w), min(y1, h)


def point_in_norm_bbox(nx, ny, bbox):
    return bbox[0] <= nx <= bbox[2] and bbox[1] <= ny <= bbox[3]


def norm_to_preview_pixel_irect(norm, pix_width, pix_height):
    pw = max(1, int(pix_width))
    ph = max(1, int(pix_height))
    x0 = int(math.floor(clamp01(norm[0]) * pw))
    y0 = int(math.floor(clamp01(norm[1]) * ph))
    x1 = int(math.ceil(clamp01(norm[2]) * pw))
    y1 = int(math.ceil(clamp01(norm[3]) * ph))
    x1 = max(x1, x0 + 1)
    y1 = max(y1, y0 + 1)
    x1 = min(x1, pw)
    y1 = min(y1, ph)
    return fitz.IRect(x0, y0, x1, y1)


def crop_pixmap(source_pix, irect):
    x0, y0, x1, y1 = int(irect.x0), int(irect.y0), int(irect.x1), int(irect.y1)
    cw, ch = x1 - x0, y1 - y0
    sw, sh, n = int(source_pix.width), int(source_pix.height), int(source_pix.n)
    if cw < 1 or ch < 1 or n < 3:
        raise ValueError('Recorte de pixmap inválido.')
    src = source_pix.samples
    out = bytearray(cw * ch * n)
    stride_src = sw * n
    stride_dst = cw * n
    for row in range(ch):
        src_off = (y0 + row) * stride_src + x0 * n
        dst_off = row * stride_dst
        out[dst_off:dst_off + stride_dst] = src[src_off:src_off + stride_dst]
    return fitz.Pixmap(source_pix.colorspace, cw, ch, out, source_pix.alpha)


def effective_export_dpi(page, requested_dpi):
    requested = max(72, int(requested_dpi))
    w_pt = float(page.rect.width)
    h_pt = float(page.rect.height)
    for dpi in range(requested, 71, -25):
        pw = int(w_pt / 72.0 * dpi)
        ph = int(h_pt / 72.0 * dpi)
        if max(pw, ph) <= MAX_PIXMAP_SIDE_PX:
            return dpi
    return 72


def render_zone_pixmap_from_preview_norm(page, bbox_norm, dpi, dest_path=None):
    """Render página @ dpi e recorta por bbox_norm (preview_image_normalized)."""
    full_pix = page.get_pixmap(dpi=dpi, alpha=False)
    page_size = [int(full_pix.width), int(full_pix.height)]
    rect = norm_to_preview_pixel_irect(bbox_norm, full_pix.width, full_pix.height)
    bounds = fitz.IRect(0, 0, full_pix.width, full_pix.height)
    rect &= bounds
    if rect.is_empty or rect.width < 1 or rect.height < 1:
        full_pix = None
        raise ValueError('Zona inválida no pixmap (bbox_norm fora da imagem).')
    zone_pix = crop_pixmap(full_pix, rect)
    full_pix = None
    if dest_path:
        os.makedirs(os.path.dirname(dest_path) or '.', exist_ok=True)
        zone_pix.save(dest_path)
    meta = {
        'method': 'preview_norm_pixmap_crop',
        'coordinate_space': 'preview_image_normalized',
        'export_dpi': dpi,
        'page_pix': page_size,
        'crop_irect': [rect.x0, rect.y0, rect.x1, rect.y1],
        'zone_pix': [int(zone_pix.width), int(zone_pix.height)],
    }
    return zone_pix, meta


def cmd_export_zones(output_root, request_path, requested_dpi):
    if fitz is None:
        raise RuntimeError('PyMuPDF não instalado. Corre: python -m pip install pymupdf')

    req = load_json(request_path)
    planta_norm = req.get('planta_bbox_norm') or req.get('planta', {}).get('bbox_norm')
    descricao_norm = req.get('descricao_bbox_norm') or req.get('descricao', {}).get('bbox_norm')
    if not planta_norm or not descricao_norm:
        raise ValueError('Request JSON precisa de planta_bbox_norm e descricao_bbox_norm.')

    session_path = os.path.join(output_root, 'session.json')
    if not os.path.isfile(session_path):
        raise FileNotFoundError('session.json em falta — gera o preview primeiro.')
    session = load_json(session_path)
    pdf_path = session.get('source_pdf')
    page_num = int(session.get('page_number', 1))
    if not pdf_path or not os.path.isfile(pdf_path):
        raise FileNotFoundError('PDF original não encontrado: ' + str(pdf_path))

    doc = fitz.open(pdf_path)
    try:
        if page_num < 1 or page_num > doc.page_count:
            raise ValueError('page fora do intervalo')
        page = doc.load_page(page_num - 1)
        dpi = effective_export_dpi(page, requested_dpi)

        planta_dir = os.path.join(output_root, 'zones', 'planta')
        descricao_dir = os.path.join(output_root, 'zones', 'descricao')
        os.makedirs(planta_dir, exist_ok=True)
        os.makedirs(descricao_dir, exist_ok=True)
        planta_png = os.path.join(planta_dir, 'preview.png')
        descricao_png = os.path.join(descricao_dir, 'preview.png')

        _, planta_meta = render_zone_pixmap_from_preview_norm(
            page, planta_norm, dpi, planta_png)
        _, desc_meta = render_zone_pixmap_from_preview_norm(
            page, descricao_norm, dpi, descricao_png)
    finally:
        doc.close()

    out = {
        'schema': 'pdf_planta_llm.zone_export.v1',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'requested_dpi': int(requested_dpi),
        'export_dpi': dpi,
        'planta_png': 'zones/planta/preview.png',
        'descricao_png': 'zones/descricao/preview.png',
        'planta': planta_meta,
        'descricao': desc_meta,
    }
    meta_path = os.path.join(output_root, 'zones_export_meta.json')
    write_json(meta_path, out)
    print(meta_path)
    return 0


def extract_vector_colors(output_root, planta_bbox_norm, page_info, preview_size):
    if fitz is None:
        return []
    session_path = os.path.join(output_root, 'session.json')
    if not os.path.isfile(session_path):
        return []
    session = load_json(session_path)
    pdf_path = session.get('source_pdf')
    page_num = int(session.get('page_number', 1))
    if not pdf_path or not os.path.isfile(pdf_path):
        return []

    pw, ph = preview_size
    counts = defaultdict(int)
    doc = fitz.open(pdf_path)
    try:
        page = doc.load_page(page_num - 1)
        rect = page.rect
        drawings = page.get_drawings()
        for d in drawings:
            color = d.get('color') or d.get('fill')
            if color is None:
                continue
            if isinstance(color, (list, tuple)) and len(color) >= 3:
                rgb = tuple(int(max(0, min(255, round(c * 255 if c <= 1 else c)))) for c in color[:3])
            else:
                continue
            items = d.get('items') or []
            for it in items:
                if not it:
                    continue
                op = it[0]
                pts = []
                if op == 'l' and len(it) >= 3:
                    pts = [it[1], it[2]]
                elif op == 're' and len(it) >= 5:
                    x, y, w, h = it[1], it[2], it[3], it[4]
                    pts = [(x, y), (x + w, y + h)]
                elif op == 'c' and len(it) >= 5:
                    pts = [it[1], it[4]]
                for p in pts:
                    nx = clamp01(p.x / rect.width if hasattr(p, 'x') else p[0] / rect.width)
                    ny = clamp01(p.y / rect.height if hasattr(p, 'y') else p[1] / rect.height)
                    if point_in_norm_bbox(nx, ny, planta_bbox_norm):
                        counts[rgb] += 1
                        break
    finally:
        doc.close()

    out = []
    for rgb, cnt in sorted(counts.items(), key=lambda x: -x[1]):
        out.append({
            'rgb': list(rgb),
            'hex': rgb_to_hex(rgb),
            'vector_stroke_count': cnt,
            'source': 'pymupdf_vector',
        })
    return out


def extract_pixel_colors(planta_png_path):
    if cv2 is None or np is None:
        return [], None
    img = cv2.imread(planta_png_path)
    if img is None:
        raise FileNotFoundError('PNG planta não encontrado: ' + planta_png_path)
    h, w = img.shape[:2]
    counts = defaultdict(int)
    for y in range(0, h, PIXEL_SAMPLE_STEP):
        for x in range(0, w, PIXEL_SAMPLE_STEP):
            b, g, red = [int(v) for v in img[y, x]]
            if red >= WHITE_THRESHOLD and g >= WHITE_THRESHOLD and b >= WHITE_THRESHOLD:
                continue
            counts[(red, g, b)] += 1
    total = max(1, (h // PIXEL_SAMPLE_STEP) * (w // PIXEL_SAMPLE_STEP))
    out = []
    for rgb, cnt in sorted(counts.items(), key=lambda x: -x[1]):
        if cnt < MIN_PIXEL_SAMPLES:
            continue
        out.append({
            'rgb': [rgb[0], rgb[1], rgb[2]],
            'hex': rgb_to_hex(rgb),
            'pixel_sample_count': cnt,
            'pixel_area_ratio': r(cnt / total),
            'source': 'opencv_pixels',
        })
    return out, img


def merge_palette(vector_colors, pixel_colors, max_colors=24):
    merged = {}
    for entry in vector_colors + pixel_colors:
        key = entry['hex']
        if key not in merged:
            merged[key] = dict(entry)
        else:
            merged[key].update({k: v for k, v in entry.items() if k not in ('rgb', 'hex')})
            if 'vector_stroke_count' in entry:
                merged[key]['vector_stroke_count'] = merged[key].get('vector_stroke_count', 0) + entry['vector_stroke_count']
            if 'pixel_sample_count' in entry:
                merged[key]['pixel_sample_count'] = merged[key].get('pixel_sample_count', 0) + entry['pixel_sample_count']
    colors = list(merged.values())
    colors.sort(key=lambda c: (
        -(c.get('pixel_sample_count') or 0),
        -(c.get('vector_stroke_count') or 0),
    ))
    return colors[:max_colors]


def cmd_palette(output_root):
    _, planta = read_zones(output_root)
    bbox = planta['bbox_norm']
    planta_png = os.path.join(output_root, 'zones', 'planta', 'preview.png')
    session_path = os.path.join(output_root, 'session.json')
    preview_size = [0, 0]
    if os.path.isfile(session_path):
        session = load_json(session_path)
        preview_size = session.get('preview_size_px') or [0, 0]

    pixel_colors, _ = extract_pixel_colors(planta_png)
    vector_colors = extract_vector_colors(output_root, bbox, {}, preview_size)
    colors = merge_palette(vector_colors, pixel_colors)

    img = cv2.imread(planta_png) if cv2 is not None else None
    ih, iw = (img.shape[:2] if img is not None else (0, 0))

    out = {
        'schema': 'pdf_planta_llm.color_palette.v1',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'planta_image': 'zones/planta/preview.png',
        'image_size_px': [iw, ih],
        'color_count': len(colors),
        'colors': colors,
    }
    out_path = os.path.join(output_root, 'planta_color_palette.json')
    write_json(out_path, out)
    print(out_path)
    return 0


def color_mask(img, rgb, tolerance):
    if np is None:
        return None
    bgr = np.array([rgb[2], rgb[1], rgb[0]], dtype=np.uint8)
    lower = np.clip(bgr.astype(np.int16) - tolerance, 0, 255).astype(np.uint8)
    upper = np.clip(bgr.astype(np.int16) + tolerance, 0, 255).astype(np.uint8)
    return cv2.inRange(img, lower, upper)


def contour_centers(contours, w, h, min_area, max_area):
    items = []
    for c in contours:
        area = cv2.contourArea(c)
        if area < min_area or (max_area and area > max_area):
            continue
        m = cv2.moments(c)
        if m['m00'] <= 0:
            continue
        cx = m['m10'] / m['m00']
        cy = m['m01'] / m['m00']
        x, y, bw, bh = cv2.boundingRect(c)
        items.append({
            'center_norm': [r(cx / w), r(cy / h)],
            'bbox_norm': [r(x / w), r(y / h), r((x + bw) / w), r((y + bh) / h)],
            'area_px': int(area),
        })
    return items


def extract_polygons(contours, w, h, min_area_ratio):
    min_area = (w * h) * min_area_ratio
    polys = []
    for c in contours:
        area = cv2.contourArea(c)
        if area < min_area:
            continue
        epsilon = 0.01 * cv2.arcLength(c, True)
        approx = cv2.approxPolyDP(c, epsilon, True)
        if len(approx) < 3:
            continue
        pts = [[r(p[0][0] / w), r(p[0][1] / h)] for p in approx]
        x, y, bw, bh = cv2.boundingRect(c)
        polys.append({
            'polygon_norm': pts,
            'bbox_norm': [r(x / w), r(y / h), r((x + bw) / w), r((y + bh) / h)],
            'area_px': int(area),
        })
    return polys


def cmd_geometry(output_root):
    if cv2 is None or np is None:
        raise RuntimeError('OpenCV não instalado. Corre: python -m pip install opencv-python numpy')

    map_path = os.path.join(output_root, 'planta_color_map.json')
    if not os.path.isfile(map_path):
        raise FileNotFoundError('planta_color_map.json em falta — corre a análise LLM primeiro.')

    color_map_doc = load_json(map_path)
    mappings = color_map_doc.get('color_map') or []
    planta_png = os.path.join(output_root, 'zones', 'planta', 'preview.png')
    img = cv2.imread(planta_png)
    if img is None:
        raise FileNotFoundError(planta_png)
    h, w = img.shape[:2]
    debug_dir = os.path.join(output_root, 'zones', 'planta', 'debug')
    os.makedirs(debug_dir, exist_ok=True)

    pilares = []
    vigas = []
    lajes = []
    max_pilar_area = w * h * MAX_PILAR_AREA_RATIO

    for i, m in enumerate(mappings):
        rgb = m.get('rgb') or []
        if len(rgb) < 3:
            hexv = m.get('hex', '')
            if len(hexv) == 6:
                rgb = [int(hexv[0:2], 16), int(hexv[2:4], 16), int(hexv[4:6], 16)]
            else:
                continue
        tol = int(m.get('tolerance_rgb') or RGB_TOLERANCE_DEFAULT)
        etype = (m.get('element_type') or '').lower()
        mask = color_mask(img, rgb, tol)
        if mask is None:
            continue
        cv2.imwrite(os.path.join(debug_dir, 'mask_{:02d}_{}.png'.format(i, etype or 'color')), mask)
        kernel = np.ones((3, 3), np.uint8)
        mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, kernel)

        if etype in ('pilar', 'column', 'pilares'):
            contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
            for j, item in enumerate(contour_centers(contours, w, h, MIN_PILAR_AREA_PX, max_pilar_area)):
                item['id'] = 'pilar-cv-{}-{}'.format(i, j)
                item['color_hex'] = m.get('hex')
                pilares.append(item)
        elif etype in ('laje', 'lajes', 'slab', 'floor'):
            contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
            for j, item in enumerate(extract_polygons(contours, w, h, MIN_LAJE_AREA_RATIO)):
                item['id'] = 'laje-cv-{}-{}'.format(i, j)
                item['color_hex'] = m.get('hex')
                lajes.append(item)
        elif etype in ('viga', 'vigas', 'beam'):
            lines = cv2.HoughLinesP(mask, 1, math.pi / 180, threshold=40, minLineLength=30, maxLineGap=8)
            if lines is not None:
                for j, line in enumerate(lines[:50]):
                    x1, y1, x2, y2 = line[0]
                    vigas.append({
                        'id': 'viga-cv-{}-{}'.format(i, j),
                        'start_norm': [r(x1 / w), r(y1 / h)],
                        'end_norm': [r(x2 / w), r(y2 / h)],
                        'color_hex': m.get('hex'),
                    })

    out = {
        'schema': 'pdf_planta_llm.cv_geometry.v1',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'image_size_px': [w, h],
        'pilares': pilares,
        'vigas': vigas,
        'lajes': lajes,
        'counts': {
            'pilares': len(pilares),
            'vigas': len(vigas),
            'lajes': len(lajes),
        },
    }
    out_path = os.path.join(output_root, 'planta_cv_geometry.json')
    write_json(out_path, out)
    print(out_path)
    return 0


def main():
    if len(sys.argv) < 3:
        print(
            'Uso: pdf_planta_analyze.py <export_zones|palette|geometry> <output_root> [args…]',
            file=sys.stderr,
        )
        sys.exit(2)
    mode = sys.argv[1].lower()
    output_root = sys.argv[2]
    if mode == 'export_zones':
        if len(sys.argv) < 4:
            print(
                'Uso: pdf_planta_analyze.py export_zones <output_root> <request.json> [dpi]',
                file=sys.stderr,
            )
            sys.exit(2)
        request_path = sys.argv[3]
        dpi = int(sys.argv[4]) if len(sys.argv) > 4 else DEFAULT_ZONE_EXPORT_DPI
        sys.exit(cmd_export_zones(output_root, request_path, dpi))
    if mode == 'palette':
        sys.exit(cmd_palette(output_root))
    if mode == 'geometry':
        sys.exit(cmd_geometry(output_root))
    print('Modo desconhecido: ' + mode, file=sys.stderr)
    sys.exit(2)


if __name__ == '__main__':
    main()
