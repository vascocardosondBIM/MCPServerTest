"""
Contagens vectoriais APENAS na zona planta (sem exportar entidades individuais).

Lê session.json + pdf_extract_zones.json no output_root, filtra por bbox da planta
e grava zones/planta/planta_element_counts.json.

Uso:
  python pdf_planta_counts.py <pdf_path> <output_root> [run_mode]
"""
import datetime
import hashlib
import json
import math
import os
import sys
import time

import fitz


class StepTimer:
    """Mede duração de cada passo (ms) para diagnóstico em máquinas lentas."""

    def __init__(self):
        self._run_start = time.perf_counter()
        self.steps = []

    def add(self, step_id, label, elapsed_ms):
        self.steps.append({
            'id': step_id,
            'label': label,
            'ms': r(elapsed_ms),
        })

    def step(self, step_id, label):
        return _TimedStep(self, step_id, label)

    def to_dict(self):
        total_ms = (time.perf_counter() - self._run_start) * 1000.0
        steps = list(self.steps)
        slowest = max(steps, key=lambda s: s['ms']) if steps else None
        return {
            'schema': 'pdf_extract.planta_timing.v1',
            'unit': 'ms',
            'total_ms': r(total_ms),
            'slowest_step_id': slowest['id'] if slowest else None,
            'steps': steps,
        }


class _TimedStep:
    def __init__(self, timer, step_id, label):
        self._timer = timer
        self._step_id = step_id
        self._label = label
        self._t0 = 0.0

    def __enter__(self):
        self._t0 = time.perf_counter()
        return self

    def __exit__(self, exc_type, exc, tb):
        elapsed_ms = (time.perf_counter() - self._t0) * 1000.0
        self._timer.add(self._step_id, self._label, elapsed_ms)
        return False

MAX_TOP_COLORS = 16
MIN_ENTITIES_PER_SIGNIFICANT_COLOR = 8
MIN_SIGNIFICANT_COLORS_FOR_WORKABLE = 3
PIXEL_COLOR_TOLERANCE_RGB = 24
PIXEL_SAMPLE_STEP = 3
MIN_PIXEL_AREA_RATIO_SIGNIFICANT = 0.008
MIN_PIXEL_SAMPLES_PER_COLOR = 40
MAX_EXPORT_COLOR_GROUPS = 256
MIN_MASK_PIXELS = 8
WHITE_THRESHOLD = 248
COLOR_EXPORT_DPI = 300
VECTOR_EXPORT_DPI = COLOR_EXPORT_DPI
VECTOR_PAGE_MARGIN_PT = 2.0
COLOR_EXPORT_PIXEL_TOLERANCE = 14
COLOR_EXPORT_VECTOR_TOLERANCE = 14
COLOR_EXPORT_MERGE_TOLERANCE = 0
PIXEL_EXPORT_MIN_AREA_RATIO = 0.00002
PIXEL_EXPORT_MAX_AREA_RATIO = 0.98
PIXEL_EXPORT_SAMPLE_STEP = 1
HYBRID_ENABLE_COMPOSED = False
HYBRID_RASTER_MIN_AREA_RATIO = 0.0002
HYBRID_RASTER_MAX_EXPORT_COLORS = 6
HYBRID_RASTER_TARGET_COVERAGE = 0.84
HYBRID_RASTER_SAMPLE_STEP = 3
TOPOLOGY_MAX_LINE_PAIRS = 4000
TOPOLOGY_ENDPOINT_TOLERANCE_PT = 0.35
TOPOLOGY_MAX_PROXIMITY_LINES = 800
CONTAINED_MIN_OUTER_AREA_RATIO = 1.05
CONTAINED_BBOX_MARGIN_PT = 0.5


def normalize_run_mode(raw_mode):
    value = str(raw_mode or 'full').strip().lower()
    if value in ('vector_hybrid_v4', 'vector_hybrid', 'hybrid', 'hybrid_v4'):
        return 'vector_hybrid_v4'
    if value in ('vector', 'vectors', 'export_vector_colors'):
        return 'vector'
    if value in ('pixel', 'pixels', 'export_pixel_colors'):
        return 'pixels'
    if value in ('counts_only', 'countsonly'):
        return 'counts_only'
    return 'full'


def r(v):
    return round(float(v), 4)


def pxy(p):
    return {'x': r(p.x), 'y': r(p.y)}


def rect_to_bbox(rect):
    return [r(rect.x0), r(rect.y0), r(rect.x1), r(rect.y1)]


def stable_id(prefix, *parts):
    h = hashlib.sha256()
    for p in parts:
        h.update(str(p).encode('utf-8'))
    return prefix + '_' + h.hexdigest()[:10]


def color_to_rgb(c):
    if c is None:
        return None
    if isinstance(c, (list, tuple)) and len(c) >= 3:
        vals = [float(c[0]), float(c[1]), float(c[2])]
        scale = 255.0 if max(vals) <= 1.0 + 1e-6 else 1.0
        return [
            int(max(0, min(255, round(vals[0] * scale)))),
            int(max(0, min(255, round(vals[1] * scale)))),
            int(max(0, min(255, round(vals[2] * scale)))),
        ]
    return None


def clamp_opacity(value, default=1.0):
    try:
        if value is None:
            return float(default)
        return max(0.0, min(1.0, float(value)))
    except Exception:
        return float(default)


def blend_rgb_over_white(rgb, opacity):
    """Converte cor base + opacidade para a cor aparente sobre fundo branco."""
    if not rgb:
        return None
    op = clamp_opacity(opacity, 1.0)
    return [
        int(max(0, min(255, round(rgb[0] * op + 255.0 * (1.0 - op))))),
        int(max(0, min(255, round(rgb[1] * op + 255.0 * (1.0 - op))))),
        int(max(0, min(255, round(rgb[2] * op + 255.0 * (1.0 - op))))),
    ]


def drawing_display_rgb(drawing, kind):
    """Cor aparente (display) para stroke/fill, considerando opacidade."""
    if kind == 'stroke':
        base = color_to_rgb(drawing.get('color')) or [0, 0, 0]
        opacity = drawing.get('stroke_opacity')
    else:
        base = color_to_rgb(drawing.get('fill'))
        if base is None:
            return None
        opacity = drawing.get('fill_opacity')
    return blend_rgb_over_white(base, opacity)


def rgb_key_from_style(style, kind):
    c = style.get('stroke_color') if kind == 'stroke' else style.get('fill_color')
    rgb = color_to_rgb(c)
    if rgb is None:
        return None
    return '%d,%d,%d' % tuple(rgb)


def norm_point(pt, rotation, width, height):
    x, y = float(pt['x']), float(pt['y'])
    if rotation == 90:
        nx, ny = y, height - x
    elif rotation == 180:
        nx, ny = width - x, height - y
    elif rotation == 270:
        nx, ny = width - y, x
    else:
        nx, ny = x, y
    return {'x': r(nx), 'y': r(ny)}


def norm_bbox(b, rotation, width, height):
    pts = [
        {'x': b[0], 'y': b[1]}, {'x': b[2], 'y': b[1]},
        {'x': b[2], 'y': b[3]}, {'x': b[0], 'y': b[3]},
    ]
    npts = [norm_point(p, rotation, width, height) for p in pts]
    xs = [p['x'] for p in npts]
    ys = [p['y'] for p in npts]
    return [r(min(xs)), r(min(ys)), r(max(xs)), r(max(ys))]


def clamp01(v):
    return max(0.0, min(1.0, float(v)))


def norm_to_zone_bbox(norm, dw, dh):
    return [
        r(clamp01(norm[0]) * dw),
        r(clamp01(norm[1]) * dh),
        r(clamp01(norm[2]) * dw),
        r(clamp01(norm[3]) * dh),
    ]


def bboxes_intersect(a, b):
    return not (a[2] <= b[0] or a[0] >= b[2] or a[3] <= b[1] or a[1] >= b[3])


def point_in_bbox(pt, bb):
    return bb[0] <= pt['x'] <= bb[2] and bb[1] <= pt['y'] <= bb[3]


def line_len_pf(a, b):
    return math.hypot(float(b['x']) - float(a['x']), float(b['y']) - float(a['y']))


def seg_intersect(a1, a2, b1, b2):
    x1, y1 = float(a1['x']), float(a1['y'])
    x2, y2 = float(a2['x']), float(a2['y'])
    x3, y3 = float(b1['x']), float(b1['y'])
    x4, y4 = float(b2['x']), float(b2['y'])
    den = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4)
    if abs(den) < 1e-9:
        return None
    t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / den
    u = -((x1 - x2) * (y1 - y3) - (y1 - y2) * (x1 - x3)) / den
    if 0 <= t <= 1 and 0 <= u <= 1:
        return {'x': r(x1 + t * (x2 - x1)), 'y': r(y1 + t * (y2 - y1))}
    return None


def bbox_area(bb):
    return max(0.0, float(bb[2]) - float(bb[0])) * max(0.0, float(bb[3]) - float(bb[1]))


def bbox_contains(outer, inner, margin=CONTAINED_BBOX_MARGIN_PT, min_area_ratio=CONTAINED_MIN_OUTER_AREA_RATIO):
    if inner[0] < outer[0] - margin:
        return False
    if inner[1] < outer[1] - margin:
        return False
    if inner[2] > outer[2] + margin:
        return False
    if inner[3] > outer[3] + margin:
        return False
    oa = bbox_area(outer)
    ia = bbox_area(inner)
    if ia <= 0 or oa <= ia * min_area_ratio:
        return False
    return True


def line_fully_inside_bbox(p0, p1, bb, margin=CONTAINED_BBOX_MARGIN_PT):
    return (
        bb[0] - margin <= p0['x'] <= bb[2] + margin and
        bb[1] - margin <= p0['y'] <= bb[3] + margin and
        bb[0] - margin <= p1['x'] <= bb[2] + margin and
        bb[1] - margin <= p1['y'] <= bb[3] + margin
    )


def topology_foundation(line_entities, max_pairs=TOPOLOGY_MAX_LINE_PAIRS):
    """Interseções segmento-segmento + adjacência por extremos próximos."""
    ids = [ln['id'] for ln in line_entities]
    intersections = []
    adj = {i: set() for i in ids}
    tol = TOPOLOGY_ENDPOINT_TOLERANCE_PT
    pairs = 0
    n = len(line_entities)
    for i in range(n):
        for j in range(i + 1, n):
            if pairs >= max_pairs:
                break
            pairs += 1
            a, b = line_entities[i], line_entities[j]
            pt = seg_intersect(a['from'], a['to'], b['from'], b['to'])
            if pt:
                intersections.append({
                    'entity_a_id': a['id'],
                    'entity_b_id': b['id'],
                    'point': [pt['x'], pt['y']],
                })
                adj[a['id']].add(b['id'])
                adj[b['id']].add(a['id'])
        if pairs >= max_pairs:
            break

    cap = min(n, TOPOLOGY_MAX_PROXIMITY_LINES)
    for i in range(cap):
        for j in range(i + 1, cap):
            a, b = line_entities[i], line_entities[j]
            for pa in (a['from'], a['to']):
                for pb in (b['from'], b['to']):
                    if line_len_pf(pa, pb) <= tol:
                        adj[a['id']].add(b['id'])
                        adj[b['id']].add(a['id'])

    adjacent_entities = []
    for entity_id, neighbors in adj.items():
        if neighbors:
            adjacent_entities.append({
                'entity_id': entity_id,
                'neighbor_ids': sorted(neighbors),
            })
    return intersections, adjacent_entities


def count_contained_in(entities):
    """Entidades cujo bbox (ou linha) está contida noutra entidade de área maior."""
    contained = []
    n = len(entities)
    for i in range(n):
        inner = entities[i]
        for j in range(n):
            if i == j:
                continue
            outer = entities[j]
            if bbox_area(outer['bbox']) <= bbox_area(inner['bbox']) * CONTAINED_MIN_OUTER_AREA_RATIO:
                continue
            if inner['kind'] == 'line':
                if line_fully_inside_bbox(inner['from'], inner['to'], outer['bbox']):
                    contained.append({
                        'inner_id': inner['id'],
                        'outer_id': outer['id'],
                        'inner_kind': inner['kind'],
                        'outer_kind': outer['kind'],
                    })
            elif bbox_contains(outer['bbox'], inner['bbox']):
                contained.append({
                    'inner_id': inner['id'],
                    'outer_id': outer['id'],
                    'inner_kind': inner['kind'],
                    'outer_kind': outer['kind'],
                })
    return contained


def build_topology_entities(filtered_lines, filtered_rects, filtered_quads, filtered_hatches, run_id):
    entities = []
    for ln in filtered_lines:
        p0, p1 = ln['from'], ln['to']
        bb = [
            min(p0['x'], p1['x']), min(p0['y'], p1['y']),
            max(p0['x'], p1['x']), max(p0['y'], p1['y']),
        ]
        entities.append({
            'id': ln['id'],
            'kind': 'line',
            'from': p0,
            'to': p1,
            'bbox': [r(x) for x in bb],
        })

    rect_idx = 0
    for rc in filtered_rects:
        rect_idx += 1
        bb = rc['bbox_pt']
        entities.append({
            'id': stable_id('rect', run_id, 'topo', rect_idx, bb[0], bb[1]),
            'kind': 'rectangle',
            'bbox': bb,
        })

    quad_idx = 0
    for qd in filtered_quads:
        bb = qd.get('bbox_pt')
        if not bb:
            pts = qd.get('points', [])
            if not pts:
                continue
            xs = [p['x'] for p in pts]
            ys = [p['y'] for p in pts]
            bb = [r(min(xs)), r(min(ys)), r(max(xs)), r(max(ys))]
        quad_idx += 1
        entities.append({
            'id': stable_id('quad', run_id, 'topo', quad_idx, bb[0], bb[1]),
            'kind': 'quad',
            'bbox': bb,
        })

    hatch_idx = 0
    for h in filtered_hatches:
        hatch_idx += 1
        bb = h['bbox_pt']
        entities.append({
            'id': stable_id('hatch', run_id, 'topo', hatch_idx, bb[0], bb[1]),
            'kind': 'hatch',
            'bbox': bb,
        })

    return entities


def summarize_topology(line_entities, area_entities):
    intersections, adjacent_entities = topology_foundation(line_entities)
    contained = count_contained_in(area_entities)

    adjacency_links = sum(len(a.get('neighbor_ids') or []) for a in adjacent_entities) // 2

    return {
        'note': 'Informativo — não entra na classificação de tipo (Tipo 1–7).',
        'intersections': {
            'count': len(intersections),
            'exists': len(intersections) > 0,
        },
        'adjacent_entities': {
            'count': adjacency_links,
            'entities_with_neighbors': len(adjacent_entities),
            'exists': len(adjacent_entities) > 0,
        },
        'contained_in': {
            'count': len(contained),
            'exists': len(contained) > 0,
        },
    }


def segment_intersects_zone(p0, p1, zone):
    bb = [
        r(min(p0['x'], p1['x'])),
        r(min(p0['y'], p1['y'])),
        r(max(p0['x'], p1['x'])),
        r(max(p0['y'], p1['y'])),
    ]
    if bboxes_intersect(bb, zone):
        return True
    return point_in_bbox(p0, zone) or point_in_bbox(p1, zone)


def parse_drawings(drawings, run_id):
    lines, beziers, rectangles, quads, polylines, hatches, others = [], [], [], [], [], [], []

    for di, drawing in enumerate(drawings):
        fill = drawing.get('fill')
        color = drawing.get('color')
        width = r(drawing.get('width', 0) or 0)
        dashes = drawing.get('dashes')
        dash_list = list(dashes) if isinstance(dashes, (list, tuple)) else []
        stroke_raw = color_to_rgb(color) or [0, 0, 0]
        fill_raw = color_to_rgb(fill)
        stroke_opacity = clamp_opacity(drawing.get('stroke_opacity'), 1.0)
        fill_opacity = clamp_opacity(drawing.get('fill_opacity'), 1.0)
        stroke_c = blend_rgb_over_white(stroke_raw, stroke_opacity)
        fill_c = blend_rgb_over_white(fill_raw, fill_opacity) if fill_raw else None
        style = {
            'stroke_width_pt': width,
            'stroke_color': stroke_c,
            'fill_color': fill_c,
            'stroke_raw_color': stroke_raw,
            'fill_raw_color': fill_raw,
            'stroke_opacity': stroke_opacity,
            'fill_opacity': fill_opacity,
            'dash_pattern': [r(x) for x in dash_list],
            'drawing_index': di,
        }
        items = drawing.get('items', [])
        chain = []

        for item in items:
            if not item:
                continue
            op = item[0] if isinstance(item[0], str) else str(item[0])
            if op == 'l' and len(item) >= 3:
                fid = stable_id('ln', run_id, di, item[1].x, item[1].y, item[2].x, item[2].y)
                lines.append({
                    'id': fid,
                    'from': pxy(item[1]),
                    'to': pxy(item[2]),
                    'drawing_index': di,
                    'style': dict(style),
                })
                chain.append(fid)
            elif op == 'c' and len(item) >= 5:
                beziers.append({
                    'p1': pxy(item[1]), 'p2': pxy(item[2]),
                    'p3': pxy(item[3]), 'p4': pxy(item[4]),
                    'drawing_index': di,
                    'style': dict(style),
                })
                chain = []
            elif op == 're' and len(item) >= 2:
                rectangles.append({
                    'bbox_pt': rect_to_bbox(item[1]),
                    'drawing_index': di,
                    'style': dict(style),
                })
                chain = []
            elif op == 'qu' and len(item) >= 2:
                quad = item[1]
                pts = []
                for attr in ('ul', 'ur', 'll', 'lr'):
                    if hasattr(quad, attr):
                        pts.append(pxy(getattr(quad, attr)))
                quads.append({'points': pts, 'drawing_index': di, 'style': dict(style)})
                chain = []
            else:
                others.append({'opcode': op, 'drawing_index': di})
                chain = []

        if len(chain) >= 2:
            polylines.append({
                'segment_line_ids': list(chain),
                'drawing_index': di,
                'style': dict(style),
            })

        if fill is not None:
            hb = None
            for item in items:
                if not item or (item[0] if isinstance(item[0], str) else str(item[0])) != 're' or len(item) < 2:
                    continue
                hb = rect_to_bbox(item[1])
                break
            if hb:
                hatches.append({
                    'bbox_pt': hb,
                    'drawing_index': di,
                    'fill_color': fill_c,
                })

    return lines, beziers, rectangles, quads, polylines, hatches, others


def rgb_tuple_from_key(key):
    return tuple(int(x) for x in key.split(','))


def rgb_to_hex(rgb):
    return '#%02X%02X%02X' % tuple(rgb)


def hex_to_rgb(hex_key):
    h = hex_key.strip().lstrip('#')
    if len(h) != 6:
        return 0, 0, 0
    return int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16)


def hex_key_no_hash(hex_with_hash):
    return hex_with_hash.strip().lstrip('#').upper()


def rgb_dist_sq(r1, g1, b1, r2, g2, b2):
    return (r1 - r2) ** 2 + (g1 - g2) ** 2 + (b1 - b2) ** 2


def is_near_white_rgb(r, g, b, threshold=WHITE_THRESHOLD):
    return r >= threshold and g >= threshold and b >= threshold


def is_near_white_hex(hex_key, threshold=WHITE_THRESHOLD):
    return is_near_white_rgb(*hex_to_rgb(hex_key))


def is_export_background_pixel(rgb):
    """Só ignora papel branco no export — mantém cinzas, salmão, azul claro, etc."""
    return is_near_white_rgb(*rgb, WHITE_THRESHOLD)


def derotated_to_raw(x, y, rotation, width, height):
    rot = int(rotation) % 360
    if rot == 90:
        return float(height) - float(y), float(x)
    if rot == 180:
        return float(width) - float(x), float(height) - float(y)
    if rot == 270:
        return float(y), float(width) - float(x)
    return float(x), float(y)


def derotated_bbox_to_raw_rect(bbox, rotation, width, height):
    x0, y0, x1, y1 = [float(b) for b in bbox]
    pts = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
    raw_pts = [derotated_to_raw(px, py, rotation, width, height) for px, py in pts]
    xs = [p[0] for p in raw_pts]
    ys = [p[1] for p in raw_pts]
    return fitz.Rect(min(xs), min(ys), max(xs), max(ys))


def render_zone_pixmap_from_pdf(page, zone_bbox, rotation, raw_w, raw_h, dpi, dest_path=None):
    """Clip PDF em espaço derotado (legado — vector; não usar para zone_full_render)."""
    clip = derotated_bbox_to_raw_rect(zone_bbox, rotation, raw_w, raw_h) & page.rect
    if clip.is_empty:
        clip = page.rect
    pix = page.get_pixmap(dpi=dpi, clip=clip, alpha=False)
    if dest_path:
        os.makedirs(os.path.dirname(dest_path) or '.', exist_ok=True)
        pix.save(dest_path)
    return pix, clip


def norm_to_preview_pixel_irect(norm, pix_width, pix_height):
    """Mesmas fracções que o editor/C# (preview_image_normalized) → IRect no pixmap."""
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
    """
    Recorte por IRect copiando samples (evita Pixmap(pix, rect), que falha em PyMuPDF + Python 3.14).
    """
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


def render_zone_pixmap_from_preview_norm(page, planta_norm, dpi, dest_path=None):
    """
    Render da página como no preview (get_pixmap sem clip PDF), depois recorte por bbox_norm.
    Alinha zone_full_render e máscaras pixel com zones/planta/preview.png.
    """
    full_pix = page.get_pixmap(dpi=dpi, alpha=False)
    page_size = [int(full_pix.width), int(full_pix.height)]
    rect = norm_to_preview_pixel_irect(planta_norm, full_pix.width, full_pix.height)
    bounds = fitz.IRect(0, 0, full_pix.width, full_pix.height)
    rect &= bounds
    if rect.is_empty or rect.width < 1 or rect.height < 1:
        full_pix = None
        raise ValueError(
            'Zona planta inválida no pixmap do preview (bbox_norm fora da imagem).')
    zone_pix = crop_pixmap(full_pix, rect)
    full_pix = None
    if dest_path:
        os.makedirs(os.path.dirname(dest_path) or '.', exist_ok=True)
        zone_pix.save(dest_path)
    meta = {
        'method': 'preview_norm_pixmap_crop',
        'coordinate_space': 'preview_image_normalized',
        'page_pix': page_size,
        'crop_irect': [rect.x0, rect.y0, rect.x1, rect.y1],
        'zone_pix': [int(zone_pix.width), int(zone_pix.height)],
    }
    return zone_pix, meta


def color_keys_for_drawing(drawing):
    keys = set()
    for kind in ('stroke', 'fill'):
        rgb = drawing_display_rgb(drawing, kind)
        if rgb:
            keys.add('%02X%02X%02X' % tuple(rgb))
    if not keys:
        keys.add('000000')
    return list(keys)


def display_matrix(page, dpi):
    """
    Matriz de exibição para mapear pontos PDF -> pixels do get_pixmap.

    Importante: não aplicar page.rotation_matrix aqui. Para páginas rotacionadas,
    os pontos vindos de get_drawings() já estão no mesmo referencial usado pelo
    raster do get_pixmap(dpi=...), e aplicar rotação novamente desloca tudo.
    """
    zoom = float(dpi) / 72.0
    return fitz.Matrix(zoom, zoom)


def irects_intersect(a, b):
    return not (a & b).is_empty


def pdf_rect_to_display_irect(pdf_rect, mat):
    r = fitz.Rect(pdf_rect)
    xs, ys = [], []
    for x, y in ((r.x0, r.y0), (r.x1, r.y0), (r.x1, r.y1), (r.x0, r.y1)):
        tp = fitz.Point(x, y) * mat
        xs.append(tp.x)
        ys.append(tp.y)
    return fitz.IRect(min(xs), min(ys), max(xs), max(ys))


def _drawing_path_display_irect(drawing, mat):
    xs, ys = [], []
    for item in drawing.get('items') or []:
        if not item:
            continue
        op = item[0] if isinstance(item[0], str) else str(item[0])
        pts = []
        if op == 'l' and len(item) >= 3:
            pts = [item[1], item[2]]
        elif op == 'c' and len(item) >= 5:
            pts = [item[1], item[2], item[3], item[4]]
        elif op == 're' and len(item) >= 2:
            rc = fitz.Rect(item[1])
            pts = [
                fitz.Point(rc.x0, rc.y0), fitz.Point(rc.x1, rc.y0),
                fitz.Point(rc.x1, rc.y1), fitz.Point(rc.x0, rc.y1),
            ]
        elif op == 'qu' and len(item) >= 2:
            q = item[1]
            for attr in ('ul', 'ur', 'll', 'lr'):
                if hasattr(q, attr):
                    pts.append(getattr(q, attr))
        for pt in pts:
            tp = fitz.Point(pt.x, pt.y) * mat if hasattr(pt, 'x') else fitz.Point(pt[0], pt[1]) * mat
            xs.append(tp.x)
            ys.append(tp.y)
    if not xs:
        return fitz.IRect(0, 0, 0, 0)
    return fitz.IRect(min(xs), min(ys), max(xs), max(ys))


def drawing_intersects_crop(page, drawing, crop_irect, dpi):
    """Drawing intersecta o recorte preview (pixmap display), alinhado com zone_full_render."""
    mat = display_matrix(page, dpi)
    try:
        rect = drawing.get('rect')
        if rect is not None:
            disp = pdf_rect_to_display_irect(rect, mat)
            if not disp.is_empty:
                return irects_intersect(disp, crop_irect)
    except Exception:
        pass
    disp = _drawing_path_display_irect(drawing, mat)
    if disp.is_empty:
        return False
    return irects_intersect(disp, crop_irect)


def raw_point_to_local_pt(page, raw_pt, crop_irect, dpi, margin=0.0):
    """PDF user space → ponto local na página de export (pt), alinhado ao crop preview."""
    if hasattr(raw_pt, 'x'):
        px, py = float(raw_pt.x), float(raw_pt.y)
    else:
        px, py = float(raw_pt[0]), float(raw_pt[1])
    tp = fitz.Point(px, py) * display_matrix(page, dpi)
    lx = (tp.x - crop_irect.x0) * 72.0 / float(dpi) + margin
    ly = (tp.y - crop_irect.y0) * 72.0 / float(dpi) + margin
    return fitz.Point(lx, ly)


def raw_segment_intersects_crop(page, p0, p1, crop_irect, dpi):
    mat = display_matrix(page, dpi)
    pts = []
    for p in (p0, p1):
        tp = fitz.Point(float(p['x']), float(p['y'])) * mat
        pts.append((tp.x, tp.y))
    seg = fitz.IRect(
        min(pts[0][0], pts[1][0]), min(pts[0][1], pts[1][1]),
        max(pts[0][0], pts[1][0]), max(pts[0][1], pts[1][1]),
    )
    if irects_intersect(seg, crop_irect):
        return True
    for x, y in pts:
        if (crop_irect.x0 <= x < crop_irect.x1 and crop_irect.y0 <= y < crop_irect.y1):
            return True
    return False


def raw_bbox_intersects_crop(page, bbox_pt, crop_irect, dpi):
    mat = display_matrix(page, dpi)
    return irects_intersect(pdf_rect_to_display_irect(bbox_pt, mat), crop_irect)


def drawing_intersects_zone(drawing, zone_bbox, rotation, raw_w, raw_h):
    try:
        rect = drawing.get('rect')
        if rect is not None:
            r = fitz.Rect(rect)
            bb = norm_bbox([r.x0, r.y0, r.x1, r.y1], rotation, raw_w, raw_h)
            return bboxes_intersect(bb, zone_bbox)
    except Exception:
        pass
    return True


def drawing_matches_color(drawing, rep_hex, member_hex_keys, tolerance=COLOR_EXPORT_VECTOR_TOLERANCE):
    members = member_hex_keys or [rep_hex]
    for hk in color_keys_for_drawing(drawing):
        rgb = hex_to_rgb(hk)
        if rgb_matches_rep(rgb, rep_hex, tolerance):
            return True
        for mk in members:
            if rgb_matches_rep(rgb, mk, tolerance):
                return True
    return False


def collect_export_vector_color_hex(
        vector_colors, page_drawings, page, crop_irect, dpi,
        include_page_drawings_palette=True):
    hexes = []
    for h in vector_colors.get('all_combined_hex') or []:
        hexes.append(h)
    if include_page_drawings_palette:
        for d in page_drawings:
            if not drawing_intersects_crop(page, d, crop_irect, dpi):
                continue
            for hk in color_keys_for_drawing(d):
                if not is_near_white_hex(hk):
                    hexes.append('#' + hk)
    return hexes


def export_color_groups_for_export(hex_list, merge_tolerance=COLOR_EXPORT_MERGE_TOLERANCE):
    if merge_tolerance and merge_tolerance > 0:
        return merge_color_hex_keys(hex_list, merge_tolerance)[:MAX_EXPORT_COLOR_GROUPS]
    seen = set()
    groups = []
    for h in hex_list:
        hk = hex_key_no_hash(h)
        if not hk or hk in seen or is_near_white_hex(hk):
            continue
        seen.add(hk)
        groups.append({'rep': hk, 'members': [hk]})
        if len(groups) >= MAX_EXPORT_COLOR_GROUPS:
            break
    return groups


def merge_color_hex_keys(hex_keys, tolerance):
    keys = []
    seen = set()
    for k in hex_keys:
        hk = hex_key_no_hash(k)
        if not hk or hk in seen:
            continue
        seen.add(hk)
        keys.append(hk)

    groups = []
    used = set()
    tol_sq = tolerance * tolerance

    for k in keys:
        if k in used:
            continue
        r, g, b = hex_to_rgb(k)
        members = [k]
        used.add(k)
        for k2 in keys:
            if k2 in used:
                continue
            r2, g2, b2 = hex_to_rgb(k2)
            if rgb_dist_sq(r, g, b, r2, g2, b2) <= tol_sq:
                members.append(k2)
                used.add(k2)
        rs = sum(hex_to_rgb(m)[0] for m in members) // len(members)
        gs = sum(hex_to_rgb(m)[1] for m in members) // len(members)
        bs = sum(hex_to_rgb(m)[2] for m in members) // len(members)
        rep = '%02X%02X%02X' % (rs, gs, bs)
        groups.append({'rep': rep, 'members': members})

    groups.sort(key=lambda g: -len(g['members']))
    return groups


def build_color_mask_bytes(source_pix, target_rgb, tolerance, bg=(255, 255, 255), allowed_mask=None):
    tr, tg, tb = target_rgb
    tol_sq = tolerance * tolerance
    w, h, n = source_pix.width, source_pix.height, source_pix.n
    if n < 3:
        raise ValueError('Pixmap sem RGB')

    src = source_pix.samples
    out = bytearray(w * h * 3)
    br, bgc, bb = bg
    matched = 0

    for y in range(h):
        row_off = y * w
        for x in range(w):
            i = (row_off + x) * n
            red, green, blue = src[i], src[i + 1], src[i + 2]
            o = (row_off + x) * 3
            if allowed_mask is not None and not allowed_mask[row_off + x]:
                out[o] = br
                out[o + 1] = bgc
                out[o + 2] = bb
                continue
            if rgb_dist_sq(red, green, blue, tr, tg, tb) <= tol_sq:
                out[o] = red
                out[o + 1] = green
                out[o + 2] = blue
                matched += 1
            else:
                out[o] = br
                out[o + 1] = bgc
                out[o + 2] = bb

    return out, matched


def build_quantized_color_masks_bytes(source_pix, rep_keys, tolerance, bg=(255, 255, 255), allowed_mask=None):
    """
    Constrói máscaras de várias cores em uma única passada pelos pixels.

    Estratégia:
    - usa a mesma quantização de `scan_pixmap_colors_for_export*`;
    - evita N passadas completas (uma por cor), que era o maior gargalo.
    """
    keys = [k for k in (rep_keys or []) if k]
    if not keys:
        return {}, {}

    w, h, n = source_pix.width, source_pix.height, source_pix.n
    if n < 3:
        raise ValueError('Pixmap sem RGB')

    br, bgc, bb = bg
    white = bytearray((br, bgc, bb)) * (w * h)
    masks = {k: bytearray(white) for k in keys}
    counts = {k: 0 for k in keys}
    palette = []
    for key in keys:
        try:
            pr, pg, pb = hex_to_rgb(key)
            palette.append((key, pr, pg, pb))
        except Exception:
            continue
    if not palette:
        return {}, {}
    tol_sq = tolerance * tolerance

    src = source_pix.samples
    for y in range(h):
        row_off = y * w
        for x in range(w):
            p = row_off + x
            if allowed_mask is not None and not allowed_mask[p]:
                continue
            i = p * n
            red, green, blue = src[i], src[i + 1], src[i + 2]
            rep = None
            for key, pr, pg, pb in palette:
                if rgb_dist_sq(red, green, blue, pr, pg, pb) <= tol_sq:
                    rep = key
                    break
            if rep is None:
                continue
            o = p * 3
            out = masks[rep]
            out[o] = red
            out[o + 1] = green
            out[o + 2] = blue
            counts[rep] += 1

    return masks, counts


def save_color_mask_png(source_pix, mask_bytes, dest_path):
    w, h = source_pix.width, source_pix.height
    mask_pix = fitz.Pixmap(fitz.Colorspace(fitz.CS_RGB), w, h, mask_bytes, False)
    os.makedirs(os.path.dirname(dest_path) or '.', exist_ok=True)
    mask_pix.save(dest_path)
    mask_pix = None


def is_neutral_vector_color(rgb):
    """Ignora preto/branco/cinzento dominante no traço — não conta como cor trabalhável."""
    r, g, b = rgb
    if r <= 22 and g <= 22 and b <= 22:
        return True
    if r >= 245 and g >= 245 and b >= 245:
        return True
    if max(rgb) - min(rgb) < 28:
        return True
    return False


def is_neutral_pixel_color(rgb):
    r, g, b = rgb
    if r <= 18 and g <= 18 and b <= 18:
        return True
    if r >= 248 and g >= 248 and b >= 248:
        return True
    if max(rgb) - min(rgb) < 25:
        return True
    return False


def count_colors(entities_with_style):
    stroke_map = {}
    fill_map = {}
    combined_map = {}
    for ent in entities_with_style:
        style = ent.get('style') or {}
        sk = rgb_key_from_style(style, 'stroke')
        fk = rgb_key_from_style(style, 'fill')
        if sk:
            stroke_map[sk] = stroke_map.get(sk, 0) + 1
            combined_map[sk] = combined_map.get(sk, 0) + 1
        if fk:
            fill_map[fk] = fill_map.get(fk, 0) + 1
            combined_map[fk] = combined_map.get(fk, 0) + 1
    combined = set(stroke_map.keys()) | set(fill_map.keys())

    def top_list(m):
        items = sorted(m.items(), key=lambda kv: (-kv[1], kv[0]))[:MAX_TOP_COLORS]
        out = []
        for key, cnt in items:
            parts = [int(x) for x in key.split(',')]
            hexv = rgb_to_hex(parts)
            out.append({'rgb': key, 'hex': hexv, 'entity_count': cnt})
        return out

    significant = []
    for key, cnt in sorted(combined_map.items(), key=lambda kv: (-kv[1], kv[0])):
        rgb = rgb_tuple_from_key(key)
        if cnt < MIN_ENTITIES_PER_SIGNIFICANT_COLOR:
            continue
        if is_neutral_vector_color(rgb):
            continue
        significant.append({
            'rgb': key,
            'hex': rgb_to_hex(rgb),
            'entity_count': cnt,
            'is_significant': True,
        })

    all_combined_hex = sorted(
        {rgb_to_hex(rgb_tuple_from_key(k)) for k in combined},
        key=lambda h: h,
    )

    return {
        'distinct_stroke': len(stroke_map),
        'distinct_fill': len(fill_map),
        'distinct_combined': len(combined),
        'significant_color_count': len(significant),
        'top_stroke': top_list(stroke_map),
        'top_fill': top_list(fill_map),
        'significant_colors': significant[:MAX_TOP_COLORS],
        'all_combined_hex': all_combined_hex,
    }


def rgb_matches_rep(rgb, rep_hex, tolerance=PIXEL_COLOR_TOLERANCE_RGB):
    tr, tg, tb = hex_to_rgb(rep_hex)
    r, g, b = rgb if isinstance(rgb, (list, tuple)) else rgb_tuple_from_key(rgb)
    tol_sq = tolerance * tolerance
    return rgb_dist_sq(r, g, b, tr, tg, tb) <= tol_sq


def style_matches_rep_hex(style, rep_hex, member_hex_keys, tolerance=PIXEL_COLOR_TOLERANCE_RGB):
    for kind in ('stroke', 'fill'):
        key = rgb_key_from_style(style, kind)
        if not key:
            continue
        rgb = rgb_tuple_from_key(key)
        if rgb_matches_rep(rgb, rep_hex, tolerance):
            return True
        for mk in member_hex_keys:
            if rgb_matches_rep(rgb, mk, tolerance):
                return True
    return False


def hatch_matches_rep_hex(hatch, rep_hex, member_hex_keys, tolerance=PIXEL_COLOR_TOLERANCE_RGB):
    fc = hatch.get('fill_color')
    if not fc:
        return False
    rgb = tuple(fc) if isinstance(fc, (list, tuple)) else rgb_tuple_from_key(str(fc))
    if rgb_matches_rep(rgb, rep_hex, tolerance):
        return True
    for mk in member_hex_keys:
        if rgb_matches_rep(rgb, mk, tolerance):
            return True
    return False


def _fitz_rgb01(rgb):
    if not rgb:
        return (0, 0, 0)
    return tuple(max(0.0, min(1.0, float(c) / 255.0)) for c in rgb[:3])


def collect_vector_entities_for_color(
        rep_hex, member_hex_keys, lines, beziers, rectangles, quads, polylines,
        hatches, line_by_id, tolerance=PIXEL_COLOR_TOLERANCE_RGB):
    members = member_hex_keys or [rep_hex]
    out_lines = []
    out_beziers = []
    out_rects = []
    out_quads = []
    out_hatches = []

    for ln in lines:
        if style_matches_rep_hex(ln.get('style') or {}, rep_hex, members, tolerance):
            out_lines.append(ln)

    for bz in beziers:
        if style_matches_rep_hex(bz.get('style') or {}, rep_hex, members, tolerance):
            out_beziers.append(bz)

    for rc in rectangles:
        if style_matches_rep_hex(rc.get('style') or {}, rep_hex, members, tolerance):
            out_rects.append(rc)

    for qd in quads:
        if style_matches_rep_hex(qd.get('style') or {}, rep_hex, members, tolerance):
            out_quads.append(qd)

    for pl in polylines:
        hit = False
        for sid in pl.get('segment_line_ids', []):
            ln = line_by_id.get(sid)
            if ln and style_matches_rep_hex(ln.get('style') or {}, rep_hex, members, tolerance):
                hit = True
                break
        if hit:
            seen = {ln['id'] for ln in out_lines}
            for sid in pl.get('segment_line_ids', []):
                ln = line_by_id.get(sid)
                if ln and ln['id'] not in seen:
                    out_lines.append(ln)
                    seen.add(ln['id'])

    for h in hatches:
        if hatch_matches_rep_hex(h, rep_hex, members, tolerance):
            out_hatches.append(h)

    total = len(out_lines) + len(out_beziers) + len(out_rects) + len(out_quads) + len(out_hatches)
    return {
        'lines': out_lines,
        'beziers': out_beziers,
        'rectangles': out_rects,
        'quads': out_quads,
        'hatches': out_hatches,
        'entity_count': total,
    }


def _shape_point_local(raw_pt, zone_bbox, rotation, raw_w, raw_h, margin):
    """Legado (derotated) — preferir raw_point_to_local_pt para export vector."""
    x0, y0, _, _ = [float(v) for v in zone_bbox]
    if hasattr(raw_pt, 'x'):
        px, py = float(raw_pt.x), float(raw_pt.y)
    else:
        px, py = float(raw_pt[0]), float(raw_pt[1])
    npt = norm_point({'x': px, 'y': py}, rotation, raw_w, raw_h)
    return fitz.Point(npt['x'] - x0 + margin, npt['y'] - y0 + margin)


def render_drawings_for_color_png(
        page, page_drawings, crop_irect, dpi,
        rep_hex, member_hex_keys, out_path):
    """Replay drawings PDF da cor — recorte alinhado ao preview (rotation_matrix)."""
    cw = max(1, int(crop_irect.width))
    ch = max(1, int(crop_irect.height))
    w_pt = max(1.0, cw * 72.0 / float(dpi))
    h_pt = max(1.0, ch * 72.0 / float(dpi))
    margin = VECTOR_PAGE_MARGIN_PT
    members = member_hex_keys or [rep_hex]

    selected = []
    for d in page_drawings:
        if not drawing_intersects_crop(page, d, crop_irect, dpi):
            continue
        if drawing_matches_color(d, rep_hex, members):
            selected.append(d)

    doc = fitz.open()
    out_page = doc.new_page(width=w_pt + 2 * margin, height=h_pt + 2 * margin)

    def lpt(raw_pt):
        return raw_point_to_local_pt(page, raw_pt, crop_irect, dpi, margin)

    for d in selected:
        stroke = color_to_rgb(d.get('color')) or [0, 0, 0]
        fill = color_to_rgb(d.get('fill'))
        stroke_opacity = clamp_opacity(d.get('stroke_opacity'), 1.0)
        fill_opacity = clamp_opacity(d.get('fill_opacity'), 1.0)
        width = max(0.1, float(d.get('width') or 0.5))
        sh = out_page.new_shape()
        has_path = False
        for item in d.get('items') or []:
            if not item:
                continue
            op = item[0] if isinstance(item[0], str) else str(item[0])
            if op == 'l' and len(item) >= 3:
                sh.draw_line(lpt(item[1]), lpt(item[2]))
                has_path = True
            elif op == 'c' and len(item) >= 5:
                sh.draw_bezier(lpt(item[1]), lpt(item[2]), lpt(item[3]), lpt(item[4]))
                has_path = True
            elif op == 're' and len(item) >= 2:
                r = item[1]
                rect = fitz.Rect(lpt(fitz.Point(r.x0, r.y0)), lpt(fitz.Point(r.x1, r.y1)))
                sh.draw_rect(rect)
                has_path = True
            elif op == 'qu' and len(item) >= 2:
                q = item[1]
                pts = []
                for attr in ('ul', 'ur', 'll', 'lr'):
                    if hasattr(q, attr):
                        pts.append(lpt(getattr(q, attr)))
                if len(pts) >= 4:
                    sh.draw_quad(fitz.Quad(pts[0], pts[1], pts[2], pts[3]))
                    has_path = True
        if not has_path:
            continue
        finish_kwargs = {
            'color': _fitz_rgb01(stroke),
            'width': width,
            'closePath': bool(fill),
            'stroke_opacity': stroke_opacity,
        }
        if fill:
            finish_kwargs['fill'] = _fitz_rgb01(fill)
            finish_kwargs['fill_opacity'] = fill_opacity
        sh.finish(**finish_kwargs)
        sh.commit()

    pix = out_page.get_pixmap(dpi=dpi, alpha=False)
    os.makedirs(os.path.dirname(out_path) or '.', exist_ok=True)
    pix.save(out_path)
    pix = None
    doc.close()
    return len(selected)


def render_raw_entities_for_color_png(page, crop_irect, dpi, bundle, out_path):
    """Fallback: entidades parseadas (coords PDF raw) recortadas como o preview."""
    cw = max(1, int(crop_irect.width))
    ch = max(1, int(crop_irect.height))
    w_pt = max(1.0, cw * 72.0 / float(dpi))
    h_pt = max(1.0, ch * 72.0 / float(dpi))
    margin = VECTOR_PAGE_MARGIN_PT

    doc = fitz.open()
    out_page = doc.new_page(width=w_pt + 2 * margin, height=h_pt + 2 * margin)

    def lpt_dict(p):
        return raw_point_to_local_pt(page, p, crop_irect, dpi, margin)

    for ln in bundle['lines']:
        style = ln.get('style') or {}
        stroke = style.get('stroke_raw_color') or style.get('stroke_color') or [0, 0, 0]
        stroke_opacity = clamp_opacity(style.get('stroke_opacity'), 1.0)
        width = max(0.1, float(style.get('stroke_width_pt') or 0.5))
        sh = out_page.new_shape()
        sh.draw_line(lpt_dict(ln['from']), lpt_dict(ln['to']))
        sh.finish(
            color=_fitz_rgb01(stroke),
            width=width,
            closePath=False,
            stroke_opacity=stroke_opacity,
        )
        sh.commit()

    for bz in bundle['beziers']:
        style = bz.get('style') or {}
        stroke = style.get('stroke_raw_color') or style.get('stroke_color') or [0, 0, 0]
        stroke_opacity = clamp_opacity(style.get('stroke_opacity'), 1.0)
        width = max(0.1, float(style.get('stroke_width_pt') or 0.5))
        sh = out_page.new_shape()
        sh.draw_bezier(
            lpt_dict(bz['p1']), lpt_dict(bz['p2']),
            lpt_dict(bz['p3']), lpt_dict(bz['p4']))
        sh.finish(
            color=_fitz_rgb01(stroke),
            width=width,
            closePath=False,
            stroke_opacity=stroke_opacity,
        )
        sh.commit()

    for rc in bundle['rectangles']:
        style = rc.get('style') or {}
        stroke = style.get('stroke_raw_color') or style.get('stroke_color') or [0, 0, 0]
        fill = style.get('fill_raw_color') or style.get('fill_color')
        stroke_opacity = clamp_opacity(style.get('stroke_opacity'), 1.0)
        fill_opacity = clamp_opacity(style.get('fill_opacity'), 1.0)
        bb = rc['bbox_pt']
        p0 = lpt_dict({'x': bb[0], 'y': bb[1]})
        p1 = lpt_dict({'x': bb[2], 'y': bb[3]})
        rect = fitz.Rect(p0, p1)
        sh = out_page.new_shape()
        sh.draw_rect(rect)
        if fill:
            sh.finish(
                color=_fitz_rgb01(stroke),
                fill=_fitz_rgb01(fill),
                width=0.1,
                closePath=True,
                stroke_opacity=stroke_opacity,
                fill_opacity=fill_opacity,
            )
        else:
            sh.finish(
                color=_fitz_rgb01(stroke),
                width=0.1,
                closePath=True,
                stroke_opacity=stroke_opacity,
            )
        sh.commit()

    for qd in bundle['quads']:
        style = qd.get('style') or {}
        stroke = style.get('stroke_raw_color') or style.get('stroke_color') or [0, 0, 0]
        fill = style.get('fill_raw_color') or style.get('fill_color')
        stroke_opacity = clamp_opacity(style.get('stroke_opacity'), 1.0)
        fill_opacity = clamp_opacity(style.get('fill_opacity'), 1.0)
        pts = qd.get('points') or []
        if len(pts) < 4:
            continue
        lpts = [lpt_dict(p) for p in pts[:4]]
        sh = out_page.new_shape()
        sh.draw_quad(fitz.Quad(lpts[0], lpts[1], lpts[2], lpts[3]))
        if fill:
            sh.finish(
                color=_fitz_rgb01(stroke),
                fill=_fitz_rgb01(fill),
                width=0.1,
                closePath=True,
                stroke_opacity=stroke_opacity,
                fill_opacity=fill_opacity,
            )
        else:
            sh.finish(
                color=_fitz_rgb01(stroke),
                width=0.1,
                closePath=True,
                stroke_opacity=stroke_opacity,
            )
        sh.commit()

    for h in bundle['hatches']:
        fill = h.get('fill_color') or [0, 0, 0]
        bb = h['bbox_pt']
        p0 = lpt_dict({'x': bb[0], 'y': bb[1]})
        p1 = lpt_dict({'x': bb[2], 'y': bb[3]})
        rect = fitz.Rect(p0, p1)
        sh = out_page.new_shape()
        sh.draw_rect(rect)
        sh.finish(fill=_fitz_rgb01(fill), color=_fitz_rgb01(fill), closePath=True)
        sh.commit()

    pix = out_page.get_pixmap(dpi=dpi, alpha=False)
    os.makedirs(os.path.dirname(out_path) or '.', exist_ok=True)
    pix.save(out_path)
    pix = None
    doc.close()


def _filter_raw_entities_in_crop(page, crop_irect, dpi, lines, beziers, rectangles, quads, polylines, hatches):
    line_by_id = {ln['id']: ln for ln in lines}
    out_lines = [
        ln for ln in lines
        if raw_segment_intersects_crop(page, ln['from'], ln['to'], crop_irect, dpi)]
    out_beziers = []
    for bz in beziers:
        pts = [bz[k] for k in ('p1', 'p2', 'p3', 'p4')]
        hit = any(
            raw_segment_intersects_crop(page, pts[i], pts[i + 1], crop_irect, dpi)
            for i in range(3))
        hit = hit or raw_segment_intersects_crop(page, pts[0], pts[3], crop_irect, dpi)
        if hit:
            out_beziers.append(bz)
    out_rects = [
        rc for rc in rectangles
        if raw_bbox_intersects_crop(page, rc['bbox_pt'], crop_irect, dpi)]
    out_quads = []
    for qd in quads:
        npts = qd.get('points') or []
        if not npts:
            continue
        xs = [float(p['x']) for p in npts]
        ys = [float(p['y']) for p in npts]
        if raw_bbox_intersects_crop(
                page, [min(xs), min(ys), max(xs), max(ys)], crop_irect, dpi):
            out_quads.append(qd)
    out_polylines = []
    for pl in polylines:
        for sid in pl.get('segment_line_ids', []):
            ln = line_by_id.get(sid)
            if ln and raw_segment_intersects_crop(page, ln['from'], ln['to'], crop_irect, dpi):
                out_polylines.append(pl)
                break
    out_hatches = [
        h for h in hatches
        if raw_bbox_intersects_crop(page, h['bbox_pt'], crop_irect, dpi)]
    return out_lines, out_beziers, out_rects, out_quads, out_polylines, out_hatches


def render_vector_entities_png(bundle, zone_bbox, out_path, dpi=VECTOR_EXPORT_DPI):
    """Legado (derotated bbox) — não usar; ver render_raw_entities_for_color_png."""
    x0, y0, x1, y1 = [float(v) for v in zone_bbox]
    w_pt = max(1.0, x1 - x0)
    h_pt = max(1.0, y1 - y0)
    margin = VECTOR_PAGE_MARGIN_PT

    doc = fitz.open()
    page = doc.new_page(width=w_pt + 2 * margin, height=h_pt + 2 * margin)

    def pt(p):
        return fitz.Point(float(p['x']) - x0 + margin, float(p['y']) - y0 + margin)

    for ln in bundle['lines']:
        style = ln.get('style') or {}
        stroke = style.get('stroke_color') or [0, 0, 0]
        width = max(0.1, float(style.get('stroke_width_pt') or 0.5))
        sh = page.new_shape()
        sh.draw_line(pt(ln['from']), pt(ln['to']))
        sh.finish(color=_fitz_rgb01(stroke), width=width, closePath=False)
        sh.commit()

    for bz in bundle['beziers']:
        style = bz.get('style') or {}
        stroke = style.get('stroke_color') or [0, 0, 0]
        width = max(0.1, float(style.get('stroke_width_pt') or 0.5))
        sh = page.new_shape()
        sh.draw_bezier(pt(bz['p1']), pt(bz['p2']), pt(bz['p3']), pt(bz['p4']))
        sh.finish(color=_fitz_rgb01(stroke), width=width, closePath=False)
        sh.commit()

    for rc in bundle['rectangles']:
        style = rc.get('style') or {}
        stroke = style.get('stroke_color') or [0, 0, 0]
        fill = style.get('fill_color')
        bb = rc['bbox_pt']
        rect = fitz.Rect(
            float(bb[0]) - x0 + margin, float(bb[1]) - y0 + margin,
            float(bb[2]) - x0 + margin, float(bb[3]) - y0 + margin,
        )
        sh = page.new_shape()
        sh.draw_rect(rect)
        width = max(0.1, float(style.get('stroke_width_pt') or 0.5))
        if fill:
            sh.finish(
                color=_fitz_rgb01(stroke),
                fill=_fitz_rgb01(fill),
                width=width,
                closePath=True,
            )
        else:
            sh.finish(color=_fitz_rgb01(stroke), width=width, closePath=True)
        sh.commit()

    for qd in bundle['quads']:
        style = qd.get('style') or {}
        stroke = style.get('stroke_color') or [0, 0, 0]
        fill = style.get('fill_color')
        pts = qd.get('points', [])
        if len(pts) < 4:
            continue
        quad = fitz.Quad(pt(pts[0]), pt(pts[1]), pt(pts[2]), pt(pts[3]))
        sh = page.new_shape()
        sh.draw_quad(quad)
        width = max(0.1, float(style.get('stroke_width_pt') or 0.5))
        if fill:
            sh.finish(
                color=_fitz_rgb01(stroke),
                fill=_fitz_rgb01(fill),
                width=width,
                closePath=True,
            )
        else:
            sh.finish(color=_fitz_rgb01(stroke), width=width, closePath=True)
        sh.commit()

    for h in bundle['hatches']:
        fill = h.get('fill_color') or [0, 0, 0]
        bb = h['bbox_pt']
        rect = fitz.Rect(
            float(bb[0]) - x0 + margin, float(bb[1]) - y0 + margin,
            float(bb[2]) - x0 + margin, float(bb[3]) - y0 + margin,
        )
        sh = page.new_shape()
        sh.draw_rect(rect)
        sh.finish(fill=_fitz_rgb01(fill), color=_fitz_rgb01(fill), closePath=True)
        sh.commit()

    pix = page.get_pixmap(dpi=dpi, alpha=False)
    os.makedirs(os.path.dirname(out_path) or '.', exist_ok=True)
    pix.save(out_path)
    pix = None
    doc.close()


def _write_color_manifest(manifest, by_dir, rel_subdir):
    manifest['by_color_dir'] = rel_subdir.replace('\\', '/')
    manifest['exported_count'] = len(manifest['colors'])
    manifest['manifest'] = manifest['by_color_dir'] + '/by_color_manifest.json'
    manifest_path = os.path.join(by_dir, 'by_color_manifest.json')
    with open(manifest_path, 'w', encoding='utf-8') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    return manifest


def export_planta_by_color_vector(
        vector_colors, page, page_drawings, crop_irect, dpi,
        raw_lines, raw_beziers, raw_rects, raw_quads, raw_polylines, raw_hatches,
        planta_dir, timing_ms_out=None, include_page_drawings_palette=True, max_color_groups=None):
    """by_color_vector/{RRGGBB}/page.png — replay drawings, crop = preview norm."""
    rel_subdir = 'zones/planta/by_color_vector'
    by_dir = os.path.join(planta_dir, 'by_color_vector')
    os.makedirs(by_dir, exist_ok=True)

    manifest = {
        'schema': 'pdf_extract.planta_by_color_vector.v3',
        'render_mode': 'pdf_drawings_replay_preview_crop',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'dpi': dpi,
        'crop_irect': [crop_irect.x0, crop_irect.y0, crop_irect.x1, crop_irect.y1],
        'coordinate_space': 'preview_image_normalized',
        'tolerance_rgb': COLOR_EXPORT_VECTOR_TOLERANCE,
        'merge_tolerance': COLOR_EXPORT_MERGE_TOLERANCE,
        'colors': [],
        'skipped_colors': [],
    }

    t_loop_start = time.perf_counter()
    render_ms = 0.0
    line_by_id = {ln['id']: ln for ln in raw_lines}
    crop_lines, crop_beziers, crop_rects, crop_quads, crop_polylines, crop_hatches = (
        _filter_raw_entities_in_crop(
            page, crop_irect, dpi,
            raw_lines, raw_beziers, raw_rects, raw_quads, raw_polylines, raw_hatches))

    vector_hex = collect_export_vector_color_hex(
        vector_colors, page_drawings, page, crop_irect, dpi,
        include_page_drawings_palette=include_page_drawings_palette)
    color_groups = export_color_groups_for_export(vector_hex)
    if max_color_groups is not None:
        color_groups = color_groups[:max(1, int(max_color_groups))]

    for group in color_groups:
        hex_key = group['rep']
        members = group['members']
        if is_near_white_hex(hex_key):
            manifest['skipped_colors'].append({
                'hex': '#' + hex_key,
                'reason': 'near_white',
            })
            continue

        color_dir = os.path.join(by_dir, hex_key)
        png_path = os.path.join(color_dir, 'page.png')
        t_render = time.perf_counter()
        n_draw = render_drawings_for_color_png(
            page, page_drawings, crop_irect, dpi,
            hex_key, members, png_path)
        entity_count = 0
        if n_draw <= 0:
            bundle = collect_vector_entities_for_color(
                hex_key, members,
                crop_lines, crop_beziers, crop_rects, crop_quads,
                crop_polylines, crop_hatches, line_by_id,
                COLOR_EXPORT_VECTOR_TOLERANCE)
            entity_count = bundle['entity_count']
            if entity_count > 0:
                render_raw_entities_for_color_png(page, crop_irect, dpi, bundle, png_path)
                n_draw = 1
        render_ms += (time.perf_counter() - t_render) * 1000.0
        if n_draw <= 0:
            manifest['skipped_colors'].append({
                'hex': '#' + hex_key,
                'reason': 'no_drawings_or_entities',
            })
            continue

        manifest['colors'].append({
            'hex': '#' + hex_key,
            'member_keys': ['#' + m for m in members],
            'drawing_count': n_draw,
            'png': rel_subdir + '/' + hex_key + '/page.png',
        })

    loop_ms = (time.perf_counter() - t_loop_start) * 1000.0
    manifest['timing_ms'] = {
        'total': r(loop_ms),
        'render_pngs': r(render_ms),
        'color_count': len(manifest['colors']),
    }
    if timing_ms_out is not None:
        timing_ms_out['total'] = loop_ms
        timing_ms_out['render_pngs'] = render_ms
    return _write_color_manifest(manifest, by_dir, rel_subdir)


def build_embedded_image_mask(page, crop_irect, dpi):
    """Máscara binária (zona local) apenas onde há imagens embutidas no PDF."""
    w = max(1, int(crop_irect.width))
    h = max(1, int(crop_irect.height))
    mask = bytearray(w * h)
    mat = display_matrix(page, dpi)
    image_total = 0
    image_rects_total = 0
    image_rects_intersect = 0
    xrefs_seen = set()

    for info in page.get_images(full=True) or []:
        if not info:
            continue
        xref = int(info[0])
        if xref in xrefs_seen:
            continue
        xrefs_seen.add(xref)
        image_total += 1
        try:
            rects = page.get_image_rects(xref) or []
        except Exception:
            rects = []
        image_rects_total += len(rects)
        for rect in rects:
            disp = pdf_rect_to_display_irect(rect, mat)
            hit = disp & crop_irect
            if hit.is_empty:
                continue
            image_rects_intersect += 1
            x0 = max(0, int(hit.x0 - crop_irect.x0))
            y0 = max(0, int(hit.y0 - crop_irect.y0))
            x1 = min(w, int(hit.x1 - crop_irect.x0))
            y1 = min(h, int(hit.y1 - crop_irect.y0))
            if x1 <= x0 or y1 <= y0:
                continue
            span = x1 - x0
            row_fill = b'\x01' * span
            for y in range(y0, y1):
                off = y * w + x0
                mask[off:off + span] = row_fill

    mask_pixels = sum(mask)
    return mask, {
        'images_total': image_total,
        'image_rects_total': image_rects_total,
        'image_rects_intersecting_crop': image_rects_intersect,
        'mask_pixels': int(mask_pixels),
        'mask_area_ratio': r(mask_pixels / float(w * h)) if w * h > 0 else 0.0,
    }


def scan_pixmap_colors_for_export_masked(
        source_pix, allowed_mask, tolerance=COLOR_EXPORT_PIXEL_TOLERANCE, step_override=None):
    """Varredura de cores apenas em pixels permitidos pela máscara."""
    if source_pix is None:
        return []

    w, h, n = int(source_pix.width), int(source_pix.height), int(source_pix.n)
    if n < 3 or w < 1 or h < 1:
        return []
    if allowed_mask is None or len(allowed_mask) != (w * h):
        return []

    tol_sq = tolerance * tolerance
    clusters = []
    step = max(1, int(step_override or PIXEL_EXPORT_SAMPLE_STEP))
    samples = source_pix.samples
    total_cells = 0

    def assign(red, green, blue):
        for idx, cluster in enumerate(clusters):
            cr, cg, cb, count = cluster
            if rgb_dist_sq(red, green, blue, cr, cg, cb) <= tol_sq:
                count += 1
                nr = (cr * (count - 1) + red) // count
                ng = (cg * (count - 1) + green) // count
                nb = (cb * (count - 1) + blue) // count
                clusters[idx] = [nr, ng, nb, count]
                return
        if len(clusters) < MAX_EXPORT_COLOR_GROUPS * 4:
            clusters.append([red, green, blue, 1])

    for y in range(0, h, step):
        for x in range(0, w, step):
            mask_i = y * w + x
            if not allowed_mask[mask_i]:
                continue
            total_cells += 1
            idx = (y * w + x) * n
            if idx + 2 >= len(samples):
                continue
            red, green, blue = samples[idx], samples[idx + 1], samples[idx + 2]
            if is_export_background_pixel((red, green, blue)):
                continue
            assign(red, green, blue)

    if total_cells < 1:
        return []

    out = []
    for cr, cg, cb, cnt in sorted(clusters, key=lambda c: -c[3]):
        area_ratio = cnt / float(total_cells)
        out.append({
            'hex': '#%02X%02X%02X' % (cr, cg, cb),
            'rep': '%02X%02X%02X' % (cr, cg, cb),
            'sample_count': cnt,
            'area_ratio': r(area_ratio),
        })
    return out


def scan_pixmap_colors_for_export(source_pix, tolerance=COLOR_EXPORT_PIXEL_TOLERANCE):
    """Varredura densa no render 300 DPI da zona (não preview 96 DPI)."""
    if source_pix is None:
        return []

    w, h, n = int(source_pix.width), int(source_pix.height), int(source_pix.n)
    if n < 3 or w < 1 or h < 1:
        return []

    tol_sq = tolerance * tolerance
    clusters = []
    step = max(1, PIXEL_EXPORT_SAMPLE_STEP)
    samples = source_pix.samples
    total_cells = 0

    def assign(red, green, blue):
        for idx, cluster in enumerate(clusters):
            cr, cg, cb, count = cluster
            if rgb_dist_sq(red, green, blue, cr, cg, cb) <= tol_sq:
                count += 1
                nr = (cr * (count - 1) + red) // count
                ng = (cg * (count - 1) + green) // count
                nb = (cb * (count - 1) + blue) // count
                clusters[idx] = [nr, ng, nb, count]
                return
        if len(clusters) < MAX_EXPORT_COLOR_GROUPS * 4:
            clusters.append([red, green, blue, 1])

    for y in range(0, h, step):
        for x in range(0, w, step):
            total_cells += 1
            idx = (y * w + x) * n
            if idx + 2 >= len(samples):
                continue
            red, green, blue = samples[idx], samples[idx + 1], samples[idx + 2]
            if is_export_background_pixel((red, green, blue)):
                continue
            assign(red, green, blue)

    if total_cells < 1:
        return []

    out = []
    for cr, cg, cb, cnt in sorted(clusters, key=lambda c: -c[3]):
        area_ratio = cnt / float(total_cells)
        out.append({
            'hex': '#%02X%02X%02X' % (cr, cg, cb),
            'rep': '%02X%02X%02X' % (cr, cg, cb),
            'sample_count': cnt,
            'area_ratio': r(area_ratio),
        })
    return out


def merge_color_candidates_by_rep(items):
    merged = {}
    for item in items or []:
        rep = (item.get('rep') or '').upper()
        if not rep:
            continue
        target = merged.setdefault(rep, {
            'hex': '#' + rep,
            'rep': rep,
            'sample_count': 0,
            'area_ratio': 0.0,
        })
        target['sample_count'] += int(item.get('sample_count') or 0)
        target['area_ratio'] += float(item.get('area_ratio') or 0.0)
    out = list(merged.values())
    out.sort(key=lambda it: (-it['sample_count'], it['rep']))
    for it in out:
        it['area_ratio'] = r(it['area_ratio'])
    return out


def select_raster_embedded_export_candidates(
        merged_candidates,
        min_area_ratio=HYBRID_RASTER_MIN_AREA_RATIO,
        max_export_colors=HYBRID_RASTER_MAX_EXPORT_COLORS,
        target_coverage=HYBRID_RASTER_TARGET_COVERAGE):
    """
    Seleciona subconjunto relevante para gerar PNGs no raster_embedded.

    Mantém melhor custo/benefício:
    - prioriza cores com mais amostras;
    - limita cardinalidade de export;
    - para após cobrir % alvo de área útil.
    """
    keep = []
    skip = []
    area_acc = 0.0
    for item in merged_candidates or []:
        area = float(item.get('area_ratio') or 0.0)
        if area < float(min_area_ratio):
            skip.append({
                'hex': item.get('hex', ''),
                'area_ratio': r(area),
                'reason': 'below_hybrid_min_area_ratio',
            })
            continue
        if len(keep) >= int(max_export_colors):
            skip.append({
                'hex': item.get('hex', ''),
                'area_ratio': r(area),
                'reason': 'performance_budget_max_colors',
            })
            continue
        if area_acc >= float(target_coverage):
            skip.append({
                'hex': item.get('hex', ''),
                'area_ratio': r(area),
                'reason': 'performance_budget_target_coverage',
            })
            continue
        keep.append(item)
        area_acc += area
    return keep, skip


def export_planta_by_color_pixels(zone_pix, zone_render_path, planta_dir, timing_ms_out=None):
    """by_color_pixels/{RRGGBB}/page.png — máscara no render PDF 300 DPI da zona."""
    rel_subdir = 'zones/planta/by_color_pixels'
    by_dir = os.path.join(planta_dir, 'by_color_pixels')
    os.makedirs(by_dir, exist_ok=True)

    manifest = {
        'schema': 'pdf_extract.planta_by_color_pixels.v2',
        'render_mode': 'pixel_mask_preview_aligned_render',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'source_render': (zone_render_path or '').replace('\\', '/'),
        'dpi': COLOR_EXPORT_DPI,
        'tolerance_rgb': COLOR_EXPORT_PIXEL_TOLERANCE,
        'min_area_ratio': PIXEL_EXPORT_MIN_AREA_RATIO,
        'max_area_ratio': PIXEL_EXPORT_MAX_AREA_RATIO,
        'colors': [],
        'skipped_colors': [],
    }

    if zone_pix is None:
        manifest['note'] = 'render da zona em falta — export pixel ignorado'
        return _write_color_manifest(manifest, by_dir, rel_subdir)

    t0 = time.perf_counter()
    pixel_colors = merge_color_candidates_by_rep(scan_pixmap_colors_for_export(zone_pix))
    scan_ms = (time.perf_counter() - t0) * 1000.0

    mask_ms = 0.0
    for item in pixel_colors:
        hex_key = item['rep']
        area_ratio = float(item['area_ratio'])
        if is_near_white_hex(hex_key):
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'near_white',
            })
            continue
        if area_ratio <= PIXEL_EXPORT_MIN_AREA_RATIO:
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'below_min_area_ratio',
            })
            continue
        if area_ratio >= PIXEL_EXPORT_MAX_AREA_RATIO:
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'above_max_area_ratio',
            })
            continue

        tr, tg, tb = hex_to_rgb(hex_key)
        t_mask = time.perf_counter()
        mask_bytes, mask_pixels = build_color_mask_bytes(
            zone_pix, (tr, tg, tb), COLOR_EXPORT_PIXEL_TOLERANCE)
        mask_ms += (time.perf_counter() - t_mask) * 1000.0
        if mask_pixels < MIN_MASK_PIXELS:
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'insufficient_mask_pixels',
                'mask_pixels': mask_pixels,
            })
            continue

        color_dir = os.path.join(by_dir, hex_key)
        png_path = os.path.join(color_dir, 'page.png')
        save_color_mask_png(zone_pix, mask_bytes, png_path)
        manifest['colors'].append({
            'hex': item['hex'],
            'area_ratio': area_ratio,
            'sample_count': item['sample_count'],
            'mask_pixels': mask_pixels,
            'png': rel_subdir + '/' + hex_key + '/page.png',
        })

    zone_pix = None
    total_ms = scan_ms + mask_ms
    manifest['timing_ms'] = {
        'total': r(total_ms),
        'scan_colors': r(scan_ms),
        'build_masks': r(mask_ms),
        'color_count': len(manifest['colors']),
    }
    if timing_ms_out is not None:
        timing_ms_out['total'] = total_ms
        timing_ms_out['scan_colors'] = scan_ms
        timing_ms_out['build_masks'] = mask_ms
    return _write_color_manifest(manifest, by_dir, rel_subdir)


def export_planta_by_color_raster_embedded(zone_pix, page, crop_irect, planta_dir, dpi, timing_ms_out=None):
    """by_color_raster_embedded: cores visuais apenas de imagens embutidas no PDF na zona."""
    rel_subdir = 'zones/planta/by_color_raster_embedded'
    by_dir = os.path.join(planta_dir, 'by_color_raster_embedded')
    os.makedirs(by_dir, exist_ok=True)
    manifest = {
        'schema': 'pdf_extract.planta_by_color_raster_embedded.v4',
        'render_mode': 'embedded_image_mask_crop',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'dpi': dpi,
        'crop_irect': [crop_irect.x0, crop_irect.y0, crop_irect.x1, crop_irect.y1],
        'coordinate_space': 'preview_image_normalized',
        'tolerance_rgb': COLOR_EXPORT_PIXEL_TOLERANCE,
        'min_area_ratio': HYBRID_RASTER_MIN_AREA_RATIO,
        'max_area_ratio': PIXEL_EXPORT_MAX_AREA_RATIO,
        'max_export_colors': HYBRID_RASTER_MAX_EXPORT_COLORS,
        'target_coverage': HYBRID_RASTER_TARGET_COVERAGE,
        'sample_step': HYBRID_RASTER_SAMPLE_STEP,
        'colors': [],
        'skipped_colors': [],
    }

    if zone_pix is None:
        manifest['note'] = 'render da zona em falta — fluxo raster_embedded ignorado'
        return _write_color_manifest(manifest, by_dir, rel_subdir)

    t_mask = time.perf_counter()
    image_mask, image_meta = build_embedded_image_mask(page, crop_irect, dpi)
    mask_ms = (time.perf_counter() - t_mask) * 1000.0
    manifest['embedded_images'] = dict(image_meta)
    if image_meta.get('mask_pixels', 0) < MIN_MASK_PIXELS:
        manifest['note'] = 'zona sem imagens embutidas relevantes'
        manifest['timing_ms'] = {
            'total': r(mask_ms),
            'build_image_mask': r(mask_ms),
            'scan_colors': 0.0,
            'build_masks': 0.0,
            'color_count': 0,
        }
        if timing_ms_out is not None:
            timing_ms_out['total'] = mask_ms
            timing_ms_out['build_image_mask'] = mask_ms
            timing_ms_out['scan_colors'] = 0.0
            timing_ms_out['build_masks'] = 0.0
        return _write_color_manifest(manifest, by_dir, rel_subdir)

    t_scan = time.perf_counter()
    pixel_colors_all = merge_color_candidates_by_rep(
        scan_pixmap_colors_for_export_masked(
            zone_pix, image_mask, step_override=HYBRID_RASTER_SAMPLE_STEP))
    pixel_colors, perf_skipped = select_raster_embedded_export_candidates(
        pixel_colors_all,
        min_area_ratio=HYBRID_RASTER_MIN_AREA_RATIO,
        max_export_colors=HYBRID_RASTER_MAX_EXPORT_COLORS,
        target_coverage=HYBRID_RASTER_TARGET_COVERAGE)
    scan_ms = (time.perf_counter() - t_scan) * 1000.0
    manifest['skipped_colors'].extend(perf_skipped)
    manifest['candidate_stats'] = {
        'total_candidates': len(pixel_colors_all),
        'selected_for_masks': len(pixel_colors),
        'skipped_for_performance': len(perf_skipped),
    }

    mask_build_ms = 0.0
    eligible_items = []
    for item in pixel_colors:
        hex_key = item['rep']
        area_ratio = float(item['area_ratio'])
        if is_near_white_hex(hex_key):
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'near_white',
            })
            continue
        if area_ratio <= HYBRID_RASTER_MIN_AREA_RATIO:
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'below_min_area_ratio',
            })
            continue
        if area_ratio >= PIXEL_EXPORT_MAX_AREA_RATIO:
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'above_max_area_ratio',
            })
            continue
        eligible_items.append(item)

    t_color = time.perf_counter()
    batch_masks, batch_counts = build_quantized_color_masks_bytes(
        zone_pix,
        [it.get('rep') for it in eligible_items],
        COLOR_EXPORT_PIXEL_TOLERANCE,
        allowed_mask=image_mask)
    mask_build_ms += (time.perf_counter() - t_color) * 1000.0

    for item in eligible_items:
        hex_key = item['rep']
        area_ratio = float(item['area_ratio'])
        mask_bytes = batch_masks.get(hex_key)
        mask_pixels = int(batch_counts.get(hex_key, 0))
        if mask_pixels < MIN_MASK_PIXELS:
            manifest['skipped_colors'].append({
                'hex': item['hex'],
                'area_ratio': area_ratio,
                'reason': 'insufficient_mask_pixels',
                'mask_pixels': mask_pixels,
            })
            continue

        color_dir = os.path.join(by_dir, hex_key)
        png_path = os.path.join(color_dir, 'page.png')
        if mask_bytes is None:
            continue
        save_color_mask_png(zone_pix, mask_bytes, png_path)
        manifest['colors'].append({
            'hex': item['hex'],
            'area_ratio': area_ratio,
            'sample_count': item['sample_count'],
            'mask_pixels': mask_pixels,
            'png': rel_subdir + '/' + hex_key + '/page.png',
        })

    total_ms = mask_ms + scan_ms + mask_build_ms
    manifest['timing_ms'] = {
        'total': r(total_ms),
        'build_image_mask': r(mask_ms),
        'scan_colors': r(scan_ms),
        'build_masks': r(mask_build_ms),
        'color_count': len(manifest['colors']),
    }
    if timing_ms_out is not None:
        timing_ms_out['total'] = total_ms
        timing_ms_out['build_image_mask'] = mask_ms
        timing_ms_out['scan_colors'] = scan_ms
        timing_ms_out['build_masks'] = mask_build_ms
    return _write_color_manifest(manifest, by_dir, rel_subdir)


def build_color_sources_index(vector_manifest, raster_embedded_manifest):
    index = {}
    for item in vector_manifest.get('colors') or []:
        hexv = (item.get('hex') or '').upper()
        if not hexv:
            continue
        entry = index.setdefault(hexv, {
            'hex': hexv,
            'sources': [],
            'vector_drawing_count': 0,
            'raster_mask_pixels': 0,
            'raster_area_ratio': 0.0,
            'dominant_source': '',
            'confidence': 0.0,
        })
        entry['sources'].append('vector')
        entry['vector_drawing_count'] += int(item.get('drawing_count', 0))
    for item in raster_embedded_manifest.get('colors') or []:
        hexv = (item.get('hex') or '').upper()
        if not hexv:
            continue
        entry = index.setdefault(hexv, {
            'hex': hexv,
            'sources': [],
            'vector_drawing_count': 0,
            'raster_mask_pixels': 0,
            'raster_area_ratio': 0.0,
            'dominant_source': '',
            'confidence': 0.0,
        })
        entry['sources'].append('raster_embedded')
        entry['raster_mask_pixels'] += int(item.get('mask_pixels', 0))
        entry['raster_area_ratio'] = max(
            float(entry['raster_area_ratio']),
            float(item.get('area_ratio', 0.0)))
    out = []
    for _, entry in index.items():
        sources = sorted(set(entry['sources']))
        entry['sources'] = sources
        if len(sources) > 1:
            entry['dominant_source'] = 'mixed'
            entry['confidence'] = 0.65
        elif sources and sources[0] == 'vector':
            entry['dominant_source'] = 'vector'
            entry['confidence'] = 0.95
        elif sources:
            entry['dominant_source'] = 'raster_embedded'
            entry['confidence'] = 0.9
        else:
            entry['dominant_source'] = 'unknown'
            entry['confidence'] = 0.0
        entry['raster_area_ratio'] = r(entry['raster_area_ratio'])
        entry['confidence'] = r(entry['confidence'])
        out.append(entry)
    out.sort(key=lambda it: (it['hex']))
    return out


def build_hybrid_diagnostics(vector_manifest, raster_embedded_manifest, color_sources):
    vector_colors = len(vector_manifest.get('colors') or [])
    raster_colors = len(raster_embedded_manifest.get('colors') or [])
    mixed_colors = sum(1 for c in color_sources if c.get('dominant_source') == 'mixed')
    vector_only = sum(1 for c in color_sources if c.get('dominant_source') == 'vector')
    raster_only = sum(1 for c in color_sources if c.get('dominant_source') == 'raster_embedded')
    embedded_meta = raster_embedded_manifest.get('embedded_images') or {}
    image_ratio = float(embedded_meta.get('mask_area_ratio') or 0.0)

    if raster_colors <= 0 and image_ratio <= 0:
        classification = 'vector_pure'
    elif raster_colors > vector_colors:
        classification = 'mixed_raster_dominant'
    elif raster_colors > 0 and image_ratio >= 0.2:
        classification = 'mixed_raster_dominant'
    elif raster_colors > 0:
        classification = 'vector_dominant'
    else:
        classification = 'vector_pure'

    return {
        'classification': classification,
        'vector_color_count': vector_colors,
        'raster_embedded_color_count': raster_colors,
        'mixed_color_count': mixed_colors,
        'vector_only_color_count': vector_only,
        'raster_only_color_count': raster_only,
        'embedded_images': embedded_meta,
    }


def export_planta_colors_bundle(
        zone_pix, zone_render_path, zone_render_meta, vector_colors, page, page_drawings,
        raw_lines, raw_beziers, raw_rects, raw_quads, raw_polylines, raw_hatches,
        planta_dir, dpi=COLOR_EXPORT_DPI, run_mode='full'):
    crop = zone_render_meta.get('crop_irect')
    if not crop or len(crop) < 4:
        raise ValueError('crop_irect em falta — regera zone_full_render primeiro.')
    crop_irect = fitz.IRect(int(crop[0]), int(crop[1]), int(crop[2]), int(crop[3]))
    vec_timing = {}
    px_timing = {}
    ras_timing = {}
    run_mode = normalize_run_mode(run_mode)
    run_vector = run_mode in ('full', 'vector', 'vector_hybrid_v4')
    run_pixels = run_mode in ('full', 'pixels')
    run_raster_embedded = run_mode in ('vector_hybrid_v4',)

    vector_manifest = {
        'schema': 'pdf_extract.planta_by_color_vector.v3',
        'render_mode': 'skipped',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'colors': [],
        'skipped_colors': [],
        'note': 'fluxo vector não executado neste run_mode',
        'selected_run_mode': run_mode,
    }
    pixels_manifest = {
        'schema': 'pdf_extract.planta_by_color_pixels.v2',
        'render_mode': 'skipped',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'colors': [],
        'skipped_colors': [],
        'note': 'fluxo pixel não executado neste run_mode',
        'selected_run_mode': run_mode,
    }
    raster_embedded_manifest = {
        'schema': 'pdf_extract.planta_by_color_raster_embedded.v4',
        'render_mode': 'skipped',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'colors': [],
        'skipped_colors': [],
        'note': 'fluxo raster_embedded não executado neste run_mode',
        'selected_run_mode': run_mode,
    }
    composed_manifest = {
        'schema': 'pdf_extract.planta_by_color_composed.v4',
        'render_mode': 'skipped',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'colors': [],
        'skipped_colors': [],
        'note': 'fluxo composed desativado',
        'selected_run_mode': run_mode,
    }

    if run_vector:
        vector_manifest = export_planta_by_color_vector(
            vector_colors, page, page_drawings, crop_irect, dpi,
            raw_lines, raw_beziers, raw_rects, raw_quads, raw_polylines, raw_hatches,
            planta_dir, vec_timing,
            include_page_drawings_palette=(run_mode != 'vector_hybrid_v4'),
            max_color_groups=(24 if run_mode == 'vector_hybrid_v4' else None))
    if run_pixels:
        pixels_manifest = export_planta_by_color_pixels(
            zone_pix, zone_render_path, planta_dir, px_timing)
    if run_raster_embedded:
        raster_embedded_manifest = export_planta_by_color_raster_embedded(
            zone_pix, page, crop_irect, planta_dir, dpi, ras_timing)

    color_sources = build_color_sources_index(vector_manifest, raster_embedded_manifest)
    diagnostics = build_hybrid_diagnostics(vector_manifest, raster_embedded_manifest, color_sources)

    if run_raster_embedded and not HYBRID_ENABLE_COMPOSED:
        composed_manifest['note'] = 'composição opcional desativada por configuração'
        composed_manifest['selected_run_mode'] = run_mode

    return {
        'schema': 'pdf_extract.planta_colors_export.v4',
        'selected_run_mode': run_mode,
        'mode_profile': 'hybrid_v4' if run_mode == 'vector_hybrid_v4' else 'legacy_v3',
        'vector': vector_manifest,
        'pixels': pixels_manifest,
        'raster_embedded': raster_embedded_manifest,
        'composed': composed_manifest,
        'color_sources': color_sources,
        'diagnostics': diagnostics,
        'compat': {
            'v3_aliases': {
                'vector_manifest': vector_manifest.get('manifest', ''),
                'pixels_manifest': pixels_manifest.get('manifest', ''),
            }
        },
        'timing_ms': {
            'vector_total': r(vec_timing.get('total', 0)),
            'vector_render_pngs': r(vec_timing.get('render_pngs', 0)),
            'raster_embedded_total': r(ras_timing.get('total', 0)),
            'raster_embedded_build_image_mask': r(ras_timing.get('build_image_mask', 0)),
            'raster_embedded_scan_colors': r(ras_timing.get('scan_colors', 0)),
            'raster_embedded_build_masks': r(ras_timing.get('build_masks', 0)),
            'pixels_total': r(px_timing.get('total', 0)),
            'pixels_scan_colors': r(px_timing.get('scan_colors', 0)),
            'pixels_build_masks': r(px_timing.get('build_masks', 0)),
        },
    }


def _pixel_cluster_key(rgb, clusters):
    r, g, b = rgb
    for key in clusters:
        kr, kg, kb = key
        if (abs(r - kr) <= PIXEL_COLOR_TOLERANCE_RGB and
                abs(g - kg) <= PIXEL_COLOR_TOLERANCE_RGB and
                abs(b - kb) <= PIXEL_COLOR_TOLERANCE_RGB):
            return key
    return rgb


def analyze_planta_preview_pixels(preview_path):
    empty = {
        'source_image': preview_path.replace('\\', '/') if preview_path else '',
        'width_px': 0,
        'height_px': 0,
        'distinct_combined': 0,
        'significant_color_count': 0,
        'workable_by_pixels': False,
        'top_colors': [],
        'note': 'preview.png em falta ou ilegível',
    }
    if not preview_path or not os.path.isfile(preview_path):
        return empty

    try:
        pix = fitz.Pixmap(preview_path)
    except Exception as ex:
        empty['note'] = 'falha ao ler preview: ' + str(ex)
        return empty

    width = int(pix.width)
    height = int(pix.height)
    n = int(pix.n)
    if width < 1 or height < 1:
        pix = None
        empty['note'] = 'preview sem dimensões'
        return empty

    clusters = {}
    sampled = 0
    step = max(1, PIXEL_SAMPLE_STEP)
    samples = pix.samples

    for y in range(0, height, step):
        for x in range(0, width, step):
            idx = (y * width + x) * n
            if idx + 2 >= len(samples):
                continue
            red, green, blue = samples[idx], samples[idx + 1], samples[idx + 2]
            if is_neutral_pixel_color((red, green, blue)):
                continue
            sampled += 1
            key = _pixel_cluster_key((red, green, blue), list(clusters.keys()))
            clusters[key] = clusters.get(key, 0) + 1

    pix = None
    if sampled < 1:
        return {
            'source_image': preview_path.replace('\\', '/'),
            'width_px': width,
            'height_px': height,
            'distinct_combined': 0,
            'significant_color_count': 0,
            'workable_by_pixels': False,
            'top_colors': [],
            'note': 'amostra de pixels sem cores cromáticas',
        }

    top = []
    significant_count = 0
    for rgb, cnt in sorted(clusters.items(), key=lambda kv: (-kv[1], kv[0])):
        ratio = cnt / float(sampled)
        is_sig = (
            ratio >= MIN_PIXEL_AREA_RATIO_SIGNIFICANT or
            cnt >= MIN_PIXEL_SAMPLES_PER_COLOR
        )
        if is_sig and not is_neutral_pixel_color(rgb):
            significant_count += 1
        top.append({
            'hex': rgb_to_hex(rgb),
            'sample_count': cnt,
            'area_ratio': r(ratio),
            'is_significant': bool(is_sig and not is_neutral_pixel_color(rgb)),
        })

    workable = significant_count >= MIN_SIGNIFICANT_COLORS_FOR_WORKABLE
    return {
        'source_image': preview_path.replace('\\', '/'),
        'width_px': width,
        'height_px': height,
        'distinct_combined': len(clusters),
        'significant_color_count': significant_count,
        'workable_by_pixels': workable,
        'top_colors': top[:MAX_TOP_COLORS],
        'note': 'amostragem step=%d, tolerância RGB=%d' % (step, PIXEL_COLOR_TOLERANCE_RGB),
    }


def build_color_assessment(vector_colors, pixel_colors):
    sig_vec = int(vector_colors.get('significant_color_count', 0))
    sig_pix = int(pixel_colors.get('significant_color_count', 0))
    workable_vec = sig_vec >= MIN_SIGNIFICANT_COLORS_FOR_WORKABLE
    workable_pix = bool(pixel_colors.get('workable_by_pixels', False))
    workable = workable_vec or workable_pix

    parts = []
    if workable_vec:
        parts.append('%d cores significativas no vector (≥%d entidades, não neutras)' % (
            sig_vec, MIN_ENTITIES_PER_SIGNIFICANT_COLOR))
    if workable_pix:
        parts.append('%d cores significativas no preview (área ≥%.2f%% ou ≥%d amostras)' % (
            sig_pix, MIN_PIXEL_AREA_RATIO_SIGNIFICANT * 100.0, MIN_PIXEL_SAMPLES_PER_COLOR))
    if not parts:
        parts.append(
            'vector: %d significativas; preview: %d significativas (mín. %d para paleta trabalhável)' % (
                sig_vec, sig_pix, MIN_SIGNIFICANT_COLORS_FOR_WORKABLE))

    return {
        'workable_for_plan_type': workable,
        'workable_by_vector': workable_vec,
        'workable_by_pixels': workable_pix,
        'significant_vector_colors': sig_vec,
        'significant_pixel_colors': sig_pix,
        'rationale': '; '.join(parts),
    }


def count_text(page, rotation, raw_w, raw_h, zone_bbox, run_id):
    words = 0
    for w in page.get_text('words'):
        x0, y0, x1, y1 = w[0], w[1], w[2], w[3]
        bb = norm_bbox([x0, y0, x1, y1], rotation, raw_w, raw_h)
        if bboxes_intersect(bb, zone_bbox):
            words += 1

    blocks = 0
    spans = 0
    raw = page.get_text('dict')
    for bi, block in enumerate(raw.get('blocks', [])):
        if block.get('type') != 0:
            continue
        bb = norm_bbox(block.get('bbox', [0, 0, 0, 0]), rotation, raw_w, raw_h)
        block_hit = bboxes_intersect(bb, zone_bbox)
        span_in_block = 0
        for line in block.get('lines', []):
            for span in line.get('spans', []):
                if not str(span.get('text', '')).strip():
                    continue
                sbb = norm_bbox(span.get('bbox', [0, 0, 0, 0]), rotation, raw_w, raw_h)
                if bboxes_intersect(sbb, zone_bbox):
                    spans += 1
                    span_in_block += 1
        if block_hit or span_in_block > 0:
            blocks += 1

    return words, blocks, spans


def main():
    if len(sys.argv) < 3:
        print('Uso: pdf_planta_counts.py <pdf_path> <output_root> [run_mode]', file=sys.stderr)
        sys.exit(2)

    timer = StepTimer()
    pdf_path = sys.argv[1]
    output_root = sys.argv[2]
    run_mode = normalize_run_mode(sys.argv[3] if len(sys.argv) >= 4 else 'full')
    session_path = os.path.join(output_root, 'session.json')
    zones_path = os.path.join(output_root, 'pdf_extract_zones.json')

    with timer.step('load_config', 'Carregar session + zonas'):
        if not os.path.isfile(session_path):
            raise FileNotFoundError('session.json em falta: ' + session_path)
        if not os.path.isfile(zones_path):
            raise FileNotFoundError('pdf_extract_zones.json em falta — exporta as zonas primeiro.')

        with open(session_path, 'r', encoding='utf-8') as f:
            session = json.load(f)
        with open(zones_path, 'r', encoding='utf-8') as f:
            zones_doc = json.load(f)

        planta_norm = None
        for z in zones_doc.get('zones', []):
            if z.get('id') == 'planta':
                planta_norm = z.get('bbox_norm')
                break
        if not planta_norm or len(planta_norm) < 4:
            raise ValueError('Zona planta não encontrada em pdf_extract_zones.json')

        page_info = session.get('page') or {}
        page_num = int(session.get('page_number', 1))
        rotation = int(page_info.get('rotation_degrees', 0))
        raw_w = float(page_info.get('width_pt', 0))
        raw_h = float(page_info.get('height_pt', 0))
        derot_w = float(page_info.get('derotated_width_pt', raw_w))
        derot_h = float(page_info.get('derotated_height_pt', raw_h))
        preview_dpi = int(session.get('preview_dpi', 96))
        preview_size_px = session.get('preview_size_px') or []
        zone_bbox = norm_to_zone_bbox(planta_norm, derot_w, derot_h)

    with timer.step('parse_drawings', 'Abrir PDF + parse get_drawings'):
        doc = fitz.open(pdf_path)
        if page_num < 1 or page_num > doc.page_count:
            doc.close()
            raise ValueError('page fora do intervalo')
        page = doc.load_page(page_num - 1)
        run_id = stable_id('planta', output_root, pdf_path, page_num)

        lines, beziers, rectangles, quads, polylines, hatches, others = parse_drawings(
            page.get_drawings(), run_id)

    line_by_id = {ln['id']: ln for ln in lines}
    with timer.step('filter_geometry', 'Filtrar geometria na zona planta'):
        filtered_lines = []
        for ln in lines:
            p0 = norm_point(ln['from'], rotation, raw_w, raw_h)
            p1 = norm_point(ln['to'], rotation, raw_w, raw_h)
            if segment_intersects_zone(p0, p1, zone_bbox):
                filtered_lines.append({
                    **ln,
                    'from': p0,
                    'to': p1,
                })

        filtered_beziers = []
        for bz in beziers:
            pts = [norm_point(bz[k], rotation, raw_w, raw_h) for k in ('p1', 'p2', 'p3', 'p4')]
            bb = [
                min(p['x'] for p in pts), min(p['y'] for p in pts),
                max(p['x'] for p in pts), max(p['y'] for p in pts),
            ]
            if bboxes_intersect(bb, zone_bbox):
                filtered_beziers.append({
                    **bz,
                    'p1': norm_point(bz['p1'], rotation, raw_w, raw_h),
                    'p2': norm_point(bz['p2'], rotation, raw_w, raw_h),
                    'p3': norm_point(bz['p3'], rotation, raw_w, raw_h),
                    'p4': norm_point(bz['p4'], rotation, raw_w, raw_h),
                })

        filtered_rects = []
        for rc in rectangles:
            bb = norm_bbox(rc['bbox_pt'], rotation, raw_w, raw_h)
            if bboxes_intersect(bb, zone_bbox):
                filtered_rects.append({**rc, 'bbox_pt': bb})

        filtered_quads = []
        for qd in quads:
            npts = [norm_point(p, rotation, raw_w, raw_h) for p in qd.get('points', [])]
            if not npts:
                continue
            bb = [
                min(p['x'] for p in npts), min(p['y'] for p in npts),
                max(p['x'] for p in npts), max(p['y'] for p in npts),
            ]
            if bboxes_intersect(bb, zone_bbox):
                filtered_quads.append({**qd, 'points': npts, 'bbox_pt': bb})

        filtered_polylines = []
        for pl in polylines:
            hit = False
            for sid in pl.get('segment_line_ids', []):
                ln = line_by_id.get(sid)
                if not ln:
                    continue
                p0 = norm_point(ln['from'], rotation, raw_w, raw_h)
                p1 = norm_point(ln['to'], rotation, raw_w, raw_h)
                if segment_intersects_zone(p0, p1, zone_bbox):
                    hit = True
                    break
            if hit:
                filtered_polylines.append(pl)

        filtered_hatches = []
        for h in hatches:
            bb = norm_bbox(h['bbox_pt'], rotation, raw_w, raw_h)
            if bboxes_intersect(bb, zone_bbox):
                filtered_hatches.append({**h, 'bbox_pt': bb})

        drawing_in_zone = set()
        for group in (filtered_lines, filtered_beziers, filtered_rects, filtered_quads,
                      filtered_polylines, filtered_hatches):
            for ent in group:
                drawing_in_zone.add(ent.get('drawing_index'))
        filtered_others = [o for o in others if o.get('drawing_index') in drawing_in_zone]

    with timer.step('count_text', 'Contar texto na zona'):
        words, blocks, spans = count_text(page, rotation, raw_w, raw_h, zone_bbox, run_id)

    style_entities = (
        filtered_lines + filtered_beziers + filtered_rects +
        filtered_quads + filtered_polylines
    )
    with timer.step('count_colors_vector', 'Contar cores (vector)'):
        colors = count_colors(style_entities)

    planta_dir = os.path.join(output_root, 'zones', 'planta')
    os.makedirs(planta_dir, exist_ok=True)
    preview_path = os.path.join(planta_dir, 'preview.png')

    with timer.step('analyze_pixels', 'Analisar cores no preview (pixels)'):
        colors_pixels = analyze_planta_preview_pixels(preview_path)
        color_assessment = build_color_assessment(colors, colors_pixels)

    page_drawings = page.get_drawings()
    zone_render_path = os.path.join(planta_dir, 'zone_full_render.png')
    zone_pix = None
    with timer.step('render_zone_pdf', 'Render zona planta (preview norm @ %d DPI)' % COLOR_EXPORT_DPI):
        zone_pix, zone_render_meta = render_zone_pixmap_from_preview_norm(
            page, planta_norm, COLOR_EXPORT_DPI, zone_render_path)
        zone_render_meta['preview_dpi'] = preview_dpi
        zone_render_meta['export_dpi'] = COLOR_EXPORT_DPI
        zone_render_meta['selected_run_mode'] = run_mode
        if len(preview_size_px) >= 2:
            zone_render_meta['session_preview_size_px'] = [
                int(preview_size_px[0]), int(preview_size_px[1])]

    with timer.step('export_colors_bundle', 'PNG por cor (%s)' % run_mode):
        colors_export = export_planta_colors_bundle(
            zone_pix, zone_render_path, zone_render_meta, colors, page, page_drawings,
            lines, beziers, rectangles, quads, polylines, hatches,
            planta_dir, COLOR_EXPORT_DPI, run_mode)
        exp_tm = colors_export.get('timing_ms') or {}
        timer.add(
            'export_color_vector_render',
            '  ↳ vector: redesenho PNGs',
            exp_tm.get('vector_render_pngs', 0))
        timer.add(
            'export_color_raster_embedded_mask',
            '  ↳ raster_embedded: máscara de imagens',
            exp_tm.get('raster_embedded_build_image_mask', 0))
        timer.add(
            'export_color_raster_embedded_scan',
            '  ↳ raster_embedded: varredura de cores',
            exp_tm.get('raster_embedded_scan_colors', 0))
        timer.add(
            'export_color_raster_embedded_masks',
            '  ↳ raster_embedded: criar máscaras PNG',
            exp_tm.get('raster_embedded_build_masks', 0))
        timer.add(
            'export_color_pixels_scan',
            '  ↳ pixels: varredura de cores',
            exp_tm.get('pixels_scan_colors', 0))
        timer.add(
            'export_color_pixels_masks',
            '  ↳ pixels: criar máscaras PNG',
            exp_tm.get('pixels_build_masks', 0))

    zone_pix = None

    with timer.step('topology', 'Topologia (informativo)'):
        topo_entities = build_topology_entities(
            filtered_lines, filtered_rects, filtered_quads, filtered_hatches, run_id)
        topo_line_entities = [e for e in topo_entities if e['kind'] == 'line']
        topology = summarize_topology(topo_line_entities, topo_entities)

    counts = {
        'lines': len(filtered_lines),
        'polylines': len(filtered_polylines),
        'beziers': len(filtered_beziers),
        'rectangles': len(filtered_rects),
        'quads': len(filtered_quads),
        'hatches': len(filtered_hatches),
        'other_path_commands': len(filtered_others),
        'words': words,
        'text_blocks': blocks,
        'text_spans': spans,
    }
    geom_total = (
        counts['lines'] + counts['polylines'] + counts['beziers'] +
        counts['rectangles'] + counts['quads'] + counts['hatches'] +
        counts['other_path_commands']
    )
    text_total = counts['words'] + counts['text_blocks'] + counts['text_spans']

    out_schema = 'pdf_extract.planta_counts.v4' if run_mode == 'vector_hybrid_v4' else 'pdf_extract.planta_counts.v3'
    out = {
        'schema': out_schema,
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'source_pdf': pdf_path,
        'output_root': output_root,
        'run_mode': run_mode,
        'page_number': page_num,
        'zone_id': 'planta',
        'zone_label': 'Planta',
        'bbox_norm': [r(x) for x in planta_norm],
        'bbox_norm_coordinate_space': 'preview_image_normalized',
        'bbox_pt_derotated': zone_bbox,
        'coordinate_space': 'derotated_page_space',
        'zone_full_render_crop': zone_render_meta,
        'counts': counts,
        'colors': colors,
        'colors_pixels': colors_pixels,
        'color_assessment': color_assessment,
        'colors_export': colors_export,
        'zone_full_render': 'zones/planta/zone_full_render.png',
        'zone_full_render_dpi': COLOR_EXPORT_DPI,
        'topology': topology,
        'timing': timer.to_dict(),
        'totals': {
            'geometry': geom_total,
            'text': text_total,
            'grand_total': geom_total + text_total,
        },
        'note': 'Apenas contagens — sem lista de entidades individuais.',
    }

    with timer.step('write_json', 'Gravar planta_element_counts.json'):
        out_path = os.path.join(planta_dir, 'planta_element_counts.json')
        with open(out_path, 'w', encoding='utf-8') as f:
            json.dump(out, f, ensure_ascii=False, indent=2)

    doc.close()
    timing = out['timing']
    print(out_path)
    print('--- timing (ms) ---', file=sys.stderr)
    for step in timing.get('steps', []):
        print('  %6.1f  %s' % (step['ms'], step['label']), file=sys.stderr)
    print('  %6.1f  TOTAL' % timing.get('total_ms', 0), file=sys.stderr)


if __name__ == '__main__':
    main()
