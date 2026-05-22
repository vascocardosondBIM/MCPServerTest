# Esquema de tipos — PDF Extract (planta)

Classificação operacional em **7 tipos**, conforme plano actual.  
Os eixos `G-T-C` continuam a existir como sinais internos/explicáveis, mas o pipeline futuro deve decidir primeiro por `Tipo 1`–`Tipo 7`.

**Apenas organização** — export por tipo ainda não implementado.

Ficheiro gerado: `zones/planta/planta_pdf_tier.json` (`schema`: `pdf_extract.tier_profile.v1`)

---

## Tipos principais

| Tipo | Descrição operacional | Intenção futura |
|------|------------------------|-----------------|
| **Tipo 1** | Modelo com cores, elementos detalhados e separados, incluindo texto e geometria | Pipeline rico: geometria + texto + possível segmentação por cor |
| **Tipo 2** | Modelo com pouca cor, mas elementos detalhados e separados, incluindo texto e geometria | Pipeline rico sem depender muito de cor |
| **Tipo 3** | Modelo basicamente por linhas/bézier, com camadas de cores trabalháveis e variedade textual | Linework + split/apoio por cor + texto |
| **Tipo 4** | Modelo basicamente por linhas/bézier, com camadas de cores trabalháveis e sem variedade textual | Linework + cor; pouco apoio textual |
| **Tipo 5** | Modelo basicamente por linhas/bézier, sem cores suficientemente relevantes, mas com variedade textual | Linework + texto; cor ignorada |
| **Tipo 6** | Modelo basicamente por linhas/bézier, sem cores relevantes e sem variedade textual | Pipeline mínimo por linework |
| **Tipo 7** | Modelo raster / imagem, sem possibilidade útil de extrair linhas/bézier ou texto | Raster/IA visual/OCR futuro |

O JSON guarda:

- `plan_type.number`
- `plan_type.id`
- `plan_type.label`
- `plan_type.description`
- `plan_type.rationale`

Exemplo:

```json
{
  "plan_type": {
    "number": 3,
    "id": "Tipo 3",
    "label": "Linework com cores e texto"
  },
  "profile_key": "G0-T2-C1"
}
```

---

## Eixos explicáveis (`G-T-C`)

`profile_key = {G?}-{T?}-{C?}` — exemplo: `G0-T2-C1`.

| Posição | Eixo | Prioridade |
|---------|------|------------|
| 1 | Geometria (`G`) | **Máxima** — define se é vector rico, linework ou raster |
| 2 | Texto (`T`) | Qualidade / densidade de anotações |
| 3 | Cores (`C`) | Complexidade cromática (heurística; IA visual depois) |

## Eixo 1 — Geometria (prioridade 1)

Pergunta central: *é só linework ou há fills/formas complexas?*

| Tier | ID | Critério (heurística) |
|------|-----|------------------------|
| Só linework | **G0** | `rectangles + quads + hatches + other_path_commands == 0` |
| Linework + formas | **G1** | Tem rect/quads, **sem** hatches nem `other_path`, e peso de formas &lt; 20% da geometria |
| Vector rico | **G2** | `hatches ≥ 1` **ou** `other_path ≥ 1` **ou** rect+quad ≥ 20% do total geométrico |

**Tipos contados como linework:** linhas, polilinhas, bézier.  
**“Outros” que empurram para G2:** hatches, operadores de path não standard, bloco pesado de retângulos/quads.

---

## Eixo 2 — Texto (prioridade 2)

Métrica principal: **`words`** na zona planta.

| Tier | ID | Palavras (words) |
|------|-----|------------------|
| Insuficiente | **T0** | &lt; 10 — improvável servir para o efeito pretendido |
| Esparso | **T1** | 10 – 99 |
| Moderado | **T2** | 100 – 499 |
| Denso | **T3** | ≥ 500 |

Também registamos `text_blocks` e `text_spans` como sinais, sem alterar o tier.

---

## Eixo 3 — Cores (prioridade 3)

Schema `pdf_extract.planta_counts.v3` combina **vector** + **pixels** (`zones/planta/preview.png`).

### Paleta trabalhável (`color_assessment.workable_for_plan_type`)

Usada para **Tipo 3/4** (não só `% de traços pretos`):

| Fonte | Critério |
|-------|----------|
| **Vector** | ≥ 3 cores **significativas**: ≥ 8 entidades com estilo, excluindo neutras (preto/branco/cinzento) |
| **Preview** | ≥ 3 cores **significativas** na amostra de pixels: área ≥ 0,8% **ou** ≥ 40 amostras; ignora fundo branco e traço preto |

`workable_for_plan_type = workable_by_vector OR workable_by_pixels`

### Tier C0–C3

| Tier | ID | Critério |
|------|-----|----------|
| Monocromático | **C0** | Paleta **não** trabalhável (vector e preview) |
| Poucas | **C1** | Trabalhável; amplitude ≤ 5 cores (vector/significativas/preview) |
| Média | **C2** | Trabalhável; 6 – 12 |
| Alta | **C3** | Trabalhável; &gt; 12 |

Limiares em `PdfTierThresholds.cs` (`MinEntitiesPerSignificantColor`, `MinSignificantColorsForWorkablePalette`, `MinPixelAreaRatioSignificant`, …).

---

## IA (futuro)

Os 7 tipos ficam como base actual. Se no futuro a análise visual/IA mostrar que cores ou casos híbridos precisam de outra divisão, reavaliamos a taxonomia.

`ai_assist.recommended` continua no JSON quando:

- Geometria **G1** (limítrofe linework vs formas)
- Cores **C2** ou **C3**
- Texto **T0** com geometria não-G0 (pouco texto mas vector “pesado”)

A IA poderá validar tier visual e desempatar antes de escolher o pipeline de export.

---

## Export futuro (não implementado)

`future_export.status = not_implemented`

Planeado: por `Tipo 1`–`Tipo 7`, exportar **apenas** os dados relevantes, por exemplo:

| Tipo | Ideia de export |
|------|-----------------|
| Tipo 1 | Geometria rica + texto + possível split por cor |
| Tipo 2 | Geometria rica + texto, sem depender de cor |
| Tipo 3 | Linework + texto + camadas por cor |
| Tipo 4 | Linework + camadas por cor |
| Tipo 5 | Linework + texto |
| Tipo 6 | Linework mínimo |
| Tipo 7 | Raster/OCR/IA visual |

---

## Limiares configuráveis

Ver `PdfExtract/Configuration/PdfTierThresholds.cs`.

---

## Topologia informativa (não afecta Tipo 1–7)

Em `planta_element_counts.json` (`schema`: `pdf_extract.planta_counts.v2`), bloco `topology`:

| Campo | Significado |
|-------|-------------|
| `intersections` | Cruzamentos segmento-segmento entre linhas na planta |
| `adjacent_entities` | Entidades com vizinhos (interseção ou extremos próximos ≤ 0,35 pt) |
| `contained_in` | Entidades contidas noutras (bbox ou linha dentro de área maior) |

Cada um inclui `count` e `exists`. Serve para decidir se vale a pena investir em estudo topológico futuro — **não** altera o Tipo 1–7.
