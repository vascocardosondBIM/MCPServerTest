"""
PdfPlantaLlm — OCR na planta (PaddleOCR 2.x / 3.x).

Uso:
  python pdf_planta_ocr.py <output_root>
"""
from __future__ import annotations

import datetime
import inspect
import json
import os
import sys

# Paddle 3.x + oneDNN no Windows CPU → crash em onednn_instruction.cc; desligar MKLDNN.
os.environ['FLAGS_use_mkldnn'] = '0'
os.environ.setdefault('FLAGS_use_onednn', '0')
# Evita check de rede lento na 1.ª execução (PaddleX 3.x)
os.environ.setdefault('PADDLE_PDX_DISABLE_MODEL_SOURCE_CHECK', 'True')


def r(v):
    return round(float(v), 4)


def load_json(path):
    with open(path, 'r', encoding='utf-8') as f:
        return json.load(f)


def write_json(path, obj):
    os.makedirs(os.path.dirname(path) or '.', exist_ok=True)
    with open(path, 'w', encoding='utf-8') as f:
        json.dump(obj, f, indent=2, ensure_ascii=False)


def bbox_to_norm(box, img_w, img_h):
    xs = [float(p[0]) for p in box]
    ys = [float(p[1]) for p in box]
    x0, x1 = min(xs), max(xs)
    y0, y1 = min(ys), max(ys)
    cx = (x0 + x1) / 2.0
    cy = (y0 + y1) / 2.0
    return {
        'bbox_norm': [r(x0 / img_w), r(y0 / img_h), r(x1 / img_w), r(y1 / img_h)],
        'center_norm': [r(cx / img_w), r(cy / img_h)],
    }


def poly_to_box(poly):
    if poly is None:
        return None
    try:
        pts = list(poly)
    except TypeError:
        return None
    if len(pts) < 4:
        return None
    out = []
    for p in pts:
        if hasattr(p, '__len__') and len(p) >= 2:
            out.append([float(p[0]), float(p[1])])
    return out if len(out) >= 4 else None


def create_paddle_ocr():
    from paddleocr import PaddleOCR

    sig = inspect.signature(PaddleOCR.__init__)
    names = set(sig.parameters.keys())

    kwargs = {}
    if 'lang' in names:
        kwargs['lang'] = 'pt'
    if 'use_textline_orientation' in names:
        kwargs['use_textline_orientation'] = True
    elif 'use_angle_cls' in names:
        kwargs['use_angle_cls'] = True
    # Planta já orientada — mais rápido sem pré-processador de documento
    if 'use_doc_orientation_classify' in names:
        kwargs['use_doc_orientation_classify'] = False
    if 'use_doc_unwarping' in names:
        kwargs['use_doc_unwarping'] = False
    # Paddle 3.3: FLAGS_use_mkldnn no env não basta — PaddleX ignora; obrigatório aqui.
    kwargs['enable_mkldnn'] = False

    return PaddleOCR(**kwargs)


def run_infer(ocr, image_path):
    if hasattr(ocr, 'predict'):
        return ocr.predict(image_path)
    if hasattr(ocr, 'ocr'):
        return ocr.ocr(image_path, cls=True)
    raise RuntimeError('Instância PaddleOCR sem métodos predict/ocr.')


def result_to_mapping(res):
    if res is None:
        return None
    if isinstance(res, dict):
        return res
    try:
        if hasattr(res, 'json') and isinstance(res.json, dict):
            return res.json
    except Exception:
        pass
    try:
        return dict(res)
    except Exception:
        pass
    try:
        return {k: res[k] for k in ('rec_texts', 'rec_polys', 'rec_scores', 'dt_polys')}
    except Exception:
        return None


def append_line(lines, text, conf, box, w, h):
    text = str(text or '').strip()
    if not text:
        return
    if box is None:
        return
    geom = bbox_to_norm(box, w, h)
    lines.append({
        'text': text,
        'confidence': r(conf),
        'bbox_norm': geom['bbox_norm'],
        'center_norm': geom['center_norm'],
    })


def parse_v3_results(raw, w, h):
    lines = []
    if not raw:
        return lines

    pages = raw if isinstance(raw, list) else [raw]
    for page in pages:
        data = result_to_mapping(page)
        if not data:
            continue
        texts = data.get('rec_texts') or []
        polys = data.get('rec_polys') or data.get('dt_polys') or []
        scores = data.get('rec_scores') or []

        for i, text in enumerate(texts):
            poly = polys[i] if i < len(polys) else None
            box = poly_to_box(poly)
            conf = float(scores[i]) if i < len(scores) else 0.0
            append_line(lines, text, conf, box, w, h)

    return lines


def parse_v2_results(raw, w, h):
    lines = []
    if not raw:
        return lines

    blocks = raw
    if isinstance(raw, list) and len(raw) == 1 and isinstance(raw[0], list):
        blocks = raw[0]

    if not isinstance(blocks, list):
        return lines

    for item in blocks:
        if not item or len(item) < 2:
            continue
        box = poly_to_box(item[0])
        text_info = item[1]
        if not text_info or len(text_info) < 2:
            continue
        text = str(text_info[0] or '').strip()
        conf = float(text_info[1])
        append_line(lines, text, conf, box, w, h)

    return lines


def parse_ocr_results(raw, w, h):
    lines = parse_v3_results(raw, w, h)
    if lines:
        return lines
    return parse_v2_results(raw, w, h)


def run_ocr(planta_png):
    try:
        from paddleocr import PaddleOCR  # noqa: F401
    except ImportError as ex:
        raise RuntimeError(
            'PaddleOCR não instalado. Corre: python -m pip install paddlepaddle paddleocr opencv-python'
        ) from ex

    import cv2

    img = cv2.imread(planta_png)
    if img is None:
        raise FileNotFoundError('PNG planta não encontrado: ' + planta_png)
    h, w = img.shape[:2]

    ocr = create_paddle_ocr()
    raw = run_infer(ocr, planta_png)
    lines = parse_ocr_results(raw, w, h)

    return lines, [w, h]


def main():
    if len(sys.argv) < 2:
        print('Uso: pdf_planta_ocr.py <output_root>', file=sys.stderr)
        sys.exit(2)

    output_root = sys.argv[1]
    planta_png = os.path.join(output_root, 'zones', 'planta', 'preview.png')
    if not os.path.isfile(planta_png):
        raise FileNotFoundError('Exporta a zona planta primeiro: ' + planta_png)

    lines, size_px = run_ocr(planta_png)
    out = {
        'schema': 'pdf_planta_llm.ocr_raw.v1',
        'generated_at_utc': datetime.datetime.utcnow().isoformat() + 'Z',
        'source_image': 'zones/planta/preview.png',
        'image_size_px': size_px,
        'line_count': len(lines),
        'lines': lines,
    }
    out_path = os.path.join(output_root, 'planta_ocr_raw.json')
    write_json(out_path, out)
    print(out_path)
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except Exception as ex:
        print(str(ex), file=sys.stderr)
        sys.exit(1)
