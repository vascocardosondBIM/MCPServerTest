# PDF Extract (novo pipeline)

Módulo organizado para extração optimizada de PDF. O **Phase1_VectorExtraction** permanece à parte (testes).

## Fluxo actual (passo 1)

1. **Gerar Fase 1** — só gera `preview/page.png` (DPI 96) + `session.json` (sem JSON vectorial).
2. Abre o **editor de 2 zonas** automaticamente:
   - **Zona 1 — Planta** (`zones/planta/preview.png`)
   - **Zona 2 — Descrição** (`zones/descricao/preview.png`)
3. **Exportar 2 zonas** — recorta o preview, grava `pdf_extract_zones.json`, **conta elementos só na planta** e regista **sinais topológicos informativos** (intersections, adjacent_entities, contained_in — sem afectar o Tipo 1–7).

## Output

`%TEMP%\RevitSketchPoC\pdf_extract\{pdf}_page{N}_{timestamp}\`

```
preview/page.png
session.json
pdf_extract_zones.json
zones/planta/preview.png
zones/planta/zone_full_render.png              ← página PDF @ 300 DPI, recorte por bbox_norm (igual ao preview)
zones/planta/by_color_vector/{RRGGBB}/page.png   ← replay drawings PDF, crop = preview norm (rotation_matrix)
zones/planta/by_color_vector/by_color_manifest.json
zones/planta/by_color_pixels/{RRGGBB}/page.png   ← máscara pixel (0,1% < área < 80%)
zones/planta/by_color_pixels/by_color_manifest.json
zones/planta/planta_element_counts.json   ← v3: cores vector + pixels + color_assessment + colors_export + topology
zones/descricao/preview.png
```

O painel **Estado** na janela principal mostra o resumo das contagens da planta e o **tipo do PDF** (`Tipo 1`–`Tipo 7`), com `G-T-C` como sinais explicáveis.

### Tipos (esquema)

Taxonomia actual: **7 tipos operacionais**. Documentação completa: [docs/PDF_TIER_SCHEMA.md](docs/PDF_TIER_SCHEMA.md).

- `zones/planta/planta_pdf_tier.json` — classificação após exportar zonas
- Exemplo: `Tipo 3` + chave explicável `G0-T2-C1`

## Dependências

```bash
python -m pip install pymupdf
```

## Revit

Ribbon **Sketch AI PoC** → botão **PDF Extract**.
