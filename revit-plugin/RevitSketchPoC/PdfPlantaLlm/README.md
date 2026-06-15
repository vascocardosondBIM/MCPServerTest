# PDF — zonas + tags de pilares (OCR + LLM)

## Fluxo

1. **Gerar preview** @ 96 DPI + `session.json`
2. **Definir zonas** → export planta/descrição @ **96 DPI** (mesma res. que o preview de zonas)
3. **Análise automática** (ao fechar editor ou «Reanalisar planta»):
   - **PaddleOCR** na planta → `planta_ocr_raw.json`
   - **LLM** (planta + descrição) → padrão de tags (`planta_pillar_tag_spec.json`)
   - **Normalizar** texto OCR (maiúsculas, espaços, I→1, O→0…)
   - **Filtrar** com regex da LLM → `planta_pillar_tags.json`

## Artefactos

```
planta_ocr_raw.json           ← OCR bruto (texto, bbox, confiança)
planta_ocr_normalized.json    ← após normalização
planta_pillar_tag_spec.json   ← regex + exclusões da LLM
planta_pillar_tags.json       ← pilares filtrados (id, centro, bbox)
```

## Python (importante)

O Revit/plugin invoca `python` do PATH — no teu PC pode ser **3.14**, mas **PaddlePaddle só corre em 3.11** (ou 3.10).

Na pasta da DLL (`pluginsettings.json` junto a `RevitSketchPoC.dll`):

```json
"PythonExecutablePath": "C:\\...\\Python311\\python.exe",
"PythonOcrExecutablePath": ""
```

- `PythonExecutablePath` — PyMuPDF, export zonas, etc.
- `PythonOcrExecutablePath` — só OCR; se vazio, usa `PythonExecutablePath`.

Descobre o caminho do 3.11:

```bash
py -3.11 -c "import sys; print(sys.executable)"
```

## Dependências (no Python 3.11)

```bash
py -3.11 -m pip install pymupdf opencv-python numpy paddlepaddle paddleocr
```

Na primeira execução o PaddleOCR pode descarregar modelos (demora).

## LLM

`pluginsettings.json` — provider com visão (OpenAI, Ollama, Gemini, NVIDIA).

## Revit

Ribbon **Sketch AI PoC** → **PDF Zonas PNG**.
