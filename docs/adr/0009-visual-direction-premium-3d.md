# ADR-0009 — Direção visual "Premium 3D" (tema escuro, luz e movimento)

- Estado: **Aceite** (2026-12-10). Substitui a secção de cor e forma da v1 de `docs/ui-design.md`.

## Contexto
O utilizador pediu um visual premium e futurista, com 3D, cores vivas, transparências, oclusões, movimento e luzes. O esboço foi aprovado no canvas (página "Premium 3D"). A v1 era sóbria e clara.

## Decisão
- **Tema escuro "studio"**, com cartões de vidro translúcidos (gradiente + rebordo de luz + sombra profunda), botões em pílula com halo animado e o acento laranja só para ações primárias.
- **Cores vivas com significado** (grupos e classes), todas com contraste de texto ≥ 4,5:1 no pior caso (cartão sobre halo violeta). As contas estão em `docs/ui-design.md` §2.
- **3D calculado a partir dos dados**: prato holográfico (`HoloPlatter`, geometria pura em `Domain/Visualization/HoloGeometry`, testada) e treemap e blocos como antes.
- **Movimento e luz decorativos** (`AuroraBackground`, reflexo `Shine`, halos): ~30 fps, só enquanto visíveis. **Desligados** com "Mostrar animações" desativado no Windows, em alto contraste, ou com `DISKDOCTOR_NO_MOTION`.
- **Segurança da UX inalterada**: nada pré-selecionado, dry-run, confirmação com atraso, `ELIMINAR`, e estados sempre com texto e ícone.

## Alternativas
1. Manter a v1 sóbria. Rejeitada: o utilizador pediu explicitamente a nova direção.
2. 3D real com `Viewport3D`. Adiada: a projeção 2D da geometria dá o mesmo resultado visual, é testável em Linux e renderiza de forma fiável no CI (`RenderTargetBitmap`).
3. Desfoque real por trás dos cartões (acrylic). Rejeitada no MVP: o WPF não desfoca conteúdo da própria janela sem custo alto. Os cartões usam translucidez sem blur.

## Consequências
- ✅ Visual diferenciador, com efeitos que respeitam as preferências de acessibilidade do Windows.
- ⚠️ Mais trabalho de GPU/CPU com a app aberta (timers de 30 fps). Os timers param quando os elementos não estão visíveis.
- ✅ (0.2.0) A `ComboBox` tem template escuro próprio (pílula de vidro e lista em vidro), e a barra de título nativa fica em modo escuro na cor da app (atributos DWM do Windows 11), mantendo os botões nativos e o snap.
