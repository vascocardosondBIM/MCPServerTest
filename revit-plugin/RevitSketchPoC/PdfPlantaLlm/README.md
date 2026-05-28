# PDF — zonas (só PNG)

Pipeline mínimo (sem extração de dados, sem cores, sem LLM):

1. Preview da página PDF (PyMuPDF, 96 DPI).
2. Duas zonas: **Planta** e **Descrição**.
3. Exporta **apenas** 2 PNGs.

## Output

`%TEMP%\RevitSketchPoC\pdf_planta_llm\{pdf}_page{N}_{timestamp}\`

```
preview/page.png
session.json
pdf_planta_llm_zones.json
zones/planta/preview.png
zones/descricao/preview.png
```

## Revit

Ribbon **Sketch AI PoC** → **PDF Zonas PNG**.

Para contagens, cores ou tier use **PDF Extract**.
