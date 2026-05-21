"""
Contagens vectoriais APENAS na zona planta (sem exportar entidades individuais).

Lê session.json + pdf_extract_zones.json no output_root, filtra por bbox da planta
e grava zones/planta/planta_element_counts.json.

Uso:
  python pdf_planta_counts.py <pdf_path> <output_root>
"""
import datetime
import hashlib
import json
import math
import os
import sys

import fitz

MAX_TOP_COLORS = 16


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
        stroke_c = color_to_rgb(color) or [0, 0, 0]
        fill_c = color_to_rgb(fill)
        style = {
            'stroke_width_pt': width,
            'stroke_color': stroke_c,
            'fill_color': fill_c,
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


def count_colors(entities_with_style):
    stroke_map = {}
    fill_map = {}
    for ent in entities_with_style:
        style = ent.get('style') or {}
        sk = rgb_key_from_style(style, 'stroke')
        fk = rgb_key_from_style(style, 'fill')
        if sk:
            stroke_map[sk] = stroke_map.get(sk, 0) + 1
        if fk:
            fill_map[fk] = fill_map.get(fk, 0) + 1
    combined = set(stroke_map.keys()) | set(fill_map.keys())

    def top_list(m):
        items = sorted(m.items(), key=lambda kv: (-kv[1], kv[0]))[:MAX_TOP_COLORS]
        out = []
        for key, cnt in items:
            parts = [int(x) for x in key.split(',')]
            hexv = '#%02X%02X%02X' % tuple(parts)
            out.append({'rgb': key, 'hex': hexv, 'entity_count': cnt})
        return out

    return {
        'distinct_stroke': len(stroke_map),
        'distinct_fill': len(fill_map),
        'distinct_combined': len(combined),
        'top_stroke': top_list(stroke_map),
        'top_fill': top_list(fill_map),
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
        print('Uso: pdf_planta_counts.py <pdf_path> <output_root>', file=sys.stderr)
        sys.exit(2)

    pdf_path = sys.argv[1]
    output_root = sys.argv[2]
    session_path = os.path.join(output_root, 'session.json')
    zones_path = os.path.join(output_root, 'pdf_extract_zones.json')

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
    zone_bbox = norm_to_zone_bbox(planta_norm, derot_w, derot_h)

    doc = fitz.open(pdf_path)
    if page_num < 1 or page_num > doc.page_count:
        doc.close()
        raise ValueError('page fora do intervalo')
    page = doc.load_page(page_num - 1)
    run_id = stable_id('planta', output_root, pdf_path, page_num)

    lines, beziers, rectangles, quads, polylines, hatches, others = parse_drawings(
        page.get_drawings(), run_id)

    line_by_id = {ln['id']: ln for ln in lines}
    filtered_lines = []
    for ln in lines:
        p0 = norm_point(ln['from'], rotation, raw_w, raw_h)
        p1 = norm_point(ln['to'], rotation, raw_w, raw_h)
        if segment_intersects_zone(p0, p1, zone_bbox):
            filtered_lines.append(ln)

    filtered_beziers = []
    for bz in beziers:
        pts = [norm_point(bz[k], rotation, raw_w, raw_h) for k in ('p1', 'p2', 'p3', 'p4')]
        bb = [
            min(p['x'] for p in pts), min(p['y'] for p in pts),
            max(p['x'] for p in pts), max(p['y'] for p in pts),
        ]
        if bboxes_intersect(bb, zone_bbox):
            filtered_beziers.append(bz)

    filtered_rects = []
    for rc in rectangles:
        bb = norm_bbox(rc['bbox_pt'], rotation, raw_w, raw_h)
        if bboxes_intersect(bb, zone_bbox):
            filtered_rects.append(rc)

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
            filtered_quads.append(qd)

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
            filtered_hatches.append(h)

    drawing_in_zone = set()
    for group in (filtered_lines, filtered_beziers, filtered_rects, filtered_quads,
                  filtered_polylines, filtered_hatches):
        for ent in group:
            drawing_in_zone.add(ent.get('drawing_index'))
    filtered_others = [o for o in others if o.get('drawing_index') in drawing_in_zone]

    words, blocks, spans = count_text(page, rotation, raw_w, raw_h, zone_bbox, run_id)

    style_entities = (
        filtered_lines + filtered_beziers + filtered_rects +
        filtered_quads + filtered_polylines
    )
    colors = count_colors(style_entities)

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

    out = {
        'schema': 'pdf_extract.planta_counts.v1',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'source_pdf': pdf_path,
        'output_root': output_root,
        'page_number': page_num,
        'zone_id': 'planta',
        'zone_label': 'Planta',
        'bbox_norm': [r(x) for x in planta_norm],
        'bbox_pt_derotated': zone_bbox,
        'coordinate_space': 'derotated_page_space',
        'counts': counts,
        'colors': colors,
        'totals': {
            'geometry': geom_total,
            'text': text_total,
            'grand_total': geom_total + text_total,
        },
        'note': 'Apenas contagens — sem lista de entidades individuais.',
    }

    planta_dir = os.path.join(output_root, 'zones', 'planta')
    os.makedirs(planta_dir, exist_ok=True)
    out_path = os.path.join(planta_dir, 'planta_element_counts.json')
    with open(out_path, 'w', encoding='utf-8') as f:
        json.dump(out, f, ensure_ascii=False, indent=2)

    doc.close()
    print(out_path)


if __name__ == '__main__':
    main()
