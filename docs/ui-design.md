# DiskDoctor — Design de UI/UX

> **v2 "Premium 3D" (2026-12-10, ADR-0009)** substitui as cores e as formas da v1 descritas abaixo. Mantêm-se inalterados os princípios de segurança (§4), a acessibilidade e a estrutura dos ecrãs.
>
> - **Base**: escuro `#07080C`; cartões de vidro com fundo `#C712151C` + rebordo em gradiente (branco → violeta); raio 20 (cartões), 18 (pílulas).
> - **Texto**: `#F2F4F8` / `#A3ABBC` / `#8A93A6`. Contraste no pior caso (cartão sobre halo violeta): 16,0 / 7,7 / 5,7.
> - **Acento**: laranja `#FF6A2B` (gradiente `#FF9A5C→#FF5A1F`), com texto `#14100D` (6,6:1). Perigo `#FF6B85`; seguro `#5EEAD4`; rever `#FFC857`; protegido `#A8B3C7`.
> - **Grupos**: pessoais `#3D8BFF`, aplicações `#00C2A8`, VMs `#A26BFF`, caches `#FFB020`, temporários `#FF4D6D`, sistema `#7C8799`.
> - **Efeitos**:
>   - fundo com halos que derivam e chão de pontos em perspetiva em movimento;
>   - prato holográfico 3D a rodar, com etiquetas flutuantes;
>   - reflexo especular que varre os cartões ao passar o rato;
>   - botões com halo ao passar o rato e "afundamento" ao clicar.
>
>   Tudo isto desliga com "Mostrar animações" desativado ou em alto contraste.
>
> A secção 1 ("o que evitamos") mantém-se para os clichés que continuam fora: emojis, texto de marketing, cor sem significado.

Objetivo: uma ferramenta de engenharia **sóbria, densa em informação e calma**. Deve parecer um utilitário profissional (na linha das ferramentas Sysinternals ou de um IDE), não uma demo.

## 1. O que evitamos (sinais de "app feita por IA")

| Evitar | Em vez disso |
|---|---|
| Gradientes roxo/azul, glow, glassmorphism, neon | Cores sólidas e neutras, com **um** acento |
| Emojis e ícones "sparkle" | Ícones monocromáticos *Segoe Fluent Icons* (fallback: *Segoe MDL2 Assets*) |
| Cartões enormes com cantos de 16–24 px e sombras fortes | Raio de 4 px, contornos de 1 px, sombra só em diálogos |
| Texto de marketing ("✨ Liberta o teu disco!") | Linguagem factual: o quê, quanto, porquê, como volta |
| Tudo centrado, muito espaço vazio | Grelha de 8 px, tabelas densas, números alinhados à direita e tabulares |
| Cores saturadas para tudo | Cor só onde comunica significado (categoria ou risco) |

## 2. Tokens

### Cor (tema claro, base "papel e grafite")
| Token | Hex | Uso |
|---|---|---|
| `Bg` | `#F4F3F1` | Fundo da janela |
| `Surface` | `#FFFFFF` | Painéis |
| `SurfaceAlt` | `#FAF9F7` | Linhas alternadas, nav |
| `Border` | `#E2DFDA` | Contornos, divisores |
| `TextPrimary` | `#1D1C1A` | Texto |
| `TextSecondary` | `#5C5852` | Rótulos |
| `TextTertiary` | `#6B675F` | Metadados (≥ 4.5:1 em `Surface`, `Bg` e `AccentSubtle`) |
| `Accent` | `#1F5C66` | Ação primária, seleção, foco (petróleo) |
| `AccentSubtle` | `#E3EEEF` | Fundo de seleção |
| `Danger` | `#A3372A` | Eliminação permanente e erros |

Classificação (sempre com ícone e texto, nunca só cor):
| Classe | Cor | Ícone |
|---|---|---|
| SEGURO | `#2E6B47` | marca de verificação |
| REVER | `#8A5A0B` | olho |
| PROTEGIDO | `#4F5A63` | cadeado |

Categorias para os gráficos (paleta terrosa, distinguível em daltonismo deuteranópico pela luminância):
| Grupo | Hex |
|---|---|
| Sistema | `#4F5A63` |
| Aplicações | `#8C7B5E` |
| Ficheiros pessoais | `#3F6E9A` |
| Caches de desenvolvimento | `#C27C2C` |
| Temporários e dumps | `#A3503C` |
| Máquinas virtuais | `#6E5A7E` |
| Outros | `#A9A39A` |
| Livre | `#E9E6E1` |

### Tipografia
`Segoe UI Variable Text` → `Segoe UI`. Tamanhos: 12 (meta), 13 (corpo e tabelas), 15 (subtítulos), 20 (títulos de secção), 32 (números-chave). Números com `Typography.NumeralAlignment="Tabular"`.

### Forma e espaçamento
Raio de 4 px · contorno de 1 px · espaçamento 4/8/12/16/24 · navegação com 220 px · foco visível com contorno `Accent` de 2 px.

## 3. Gráficos

| Gráfico | Onde | Notas |
|---|---|---|
| **Donut de composição** | Discos | Fatias por grupo + livre; o centro mostra a % livre; a legenda tem valores |
| **Mapa de ocupação (blocos)** | Discos | Grelha de 40 × 12 blocos; cada bloco = 1/480 do volume, colorido por grupo (método do maior resto). **É uma representação proporcional, não a posição física dos clusters** (o bitmap físico exigiria admin; fora do MVP) |
| **Treemap squarified** | Análise | Retângulos proporcionais ao tamanho; clicar desce um nível; breadcrumb; cor por grupo |
| **Área: espaço livre** | Crescimento | Pontos por snapshot; existe sempre uma tabela equivalente |
| **Barras divergentes (Δ)** | Crescimento | Cresceu (cor de "Temporários") vs. diminuiu (cor de "Ficheiros pessoais"), com sinal +/− em texto |
| **Barras empilhadas** | Limpeza | Recuperável real vs. partilhado por hardlinks |

Todos os gráficos têm: nome de UI Automation, tooltips com valores exatos, legenda com texto e uma alternativa em tabela.

## 4. Segurança na limpeza (anti-acidente)

Princípio: **apagar exige uma sequência de decisões explícitas; nenhum caminho de teclado ou clique único chega lá.**

1. **Nada pré-selecionado.** As sugestões recomendam, mas és tu que marcas.
2. **Sugestões fundamentadas.** Cada uma mostra: o que é · porque é seguro (ou porque deves rever) · como volta a ser gerado · custo de voltar a gerar · avisos.
3. **Avisos automáticos**:
   - partilhado por hardlinks;
   - modificado nos últimos 7 dias;
   - ferramenta oficial não encontrada;
   - requer admin;
   - item individual > 10 GB;
   - em uso.
4. **Assistente em 4 passos**: *Escolher → Rever (dry-run) → Confirmar → Resultado*. Não dá para saltar passos.
5. **No passo Rever**:
   - nas categorias REVER, cada item vem **desmarcado** e tem de ser marcado um a um;
   - os itens recentes (< 7 dias) e os com mais de 10 GB nunca entram numa seleção em bloco (têm de ser marcados um a um);
   - os itens PROTEGIDOS nunca aparecem como selecionáveis.
6. **Confirmar**, por categoria:
   - um resumo (n itens, bytes, método, destino: Reciclagem ou comando);
   - a caixa "Revi a lista e percebo o que vai acontecer";
   - um botão que só fica ativo **3 s** depois de a caixa ser marcada.
7. **Eliminação permanente**: escreves `ELIMINAR` para a ativar (segunda confirmação).
8. **Botões destrutivos** nunca são `IsDefault` (o Enter não apaga); `Esc` cancela sempre; o foco inicial está em "Cancelar".
9. **Imediatamente antes de executar**: nova verificação da deny-list e dos bloqueios. Se algo mudou, a execução pára.
10. **Resultado**: o que foi feito, o que falhou e porquê, "Abrir Reciclagem" e o caminho do log.

## 5. Ecrãs
Ver `wireframes.md`. A disposição dos ecrãs mantém-se; a linguagem visual é a desta especificação.
