# Auto-review (Fase 7) — v0.1.0

Data: 2026-12-10. Âmbito: todo o código em `src/`, as regras e o CI. Critical e High bloqueiam o release.

## Resultado
| Severidade | Abertos | Corrigidos nesta revisão |
|---|---|---|
| Critical | 0 | 0 |
| High | 0 | 1 (encontrado pelo CI, ver H1) |
| Medium | 4 | 4 |
| Low | 5 | 0 |

## Verificado
- **Critérios críticos**: cada um tem um teste no domínio (Linux + Windows) **e** um teste de integração em NTFS real no CI Windows.
  - junction → pai: `Given_junction_to_parent_*`, `Real_junction_to_parent_*`;
  - deny-list → recusa + log: `Given_denied_path_*`, `Given_rule_item_that_resolves_into_denied_path_*`, `Canonicalizer_resolves_junction_*`;
  - processo com a cache aberta: `Given_process_with_cache_open_*` (domínio, Windows e UI);
  - hardlinks: `Given_file_with_hardlinks_*`, `Real_hardlink_is_not_reclaimable_with_both_identity_strategies`.
- **Injeção**:
  - SQL sempre parametrizado (teste com `'; DROP TABLE`);
  - HTML com encoding + CSP, sem JS (teste T4);
  - comandos externos só por id da allow-list, `UseShellExecute=false` + `ArgumentList`, PATH sem entradas relativas.
- **Concorrência**: no scanner, cada nó é escrito só pelo worker que o processa; os totais são calculados depois de todos terminarem; o dedupe de hardlinks usa `ConcurrentDictionary`.
- **Falhas parciais**: cada item tem um resultado próprio no log; um item que falha não aborta a categoria; um item que desaparece é `Skipped`.
- **Privacidade**: sem `System.Net.Http` no domínio (teste de arquitetura); logs sem conteúdo de ficheiros.

## Achados

### H1 — High (corrigido) — Limpeza dos testes de integração seguia junctions
- **O quê**: `Directory.EnumerateDirectories(AllDirectories)` do .NET seguiu o junction de teste para `C:\Windows` e entrou num ciclo. Foi detetado no CI (falharam 2 testes, sem dano: runner efémero e acesso negado).
- **Correção**: a limpeza usa o `ShellRecycler.DeletePermanently` da app, que nunca segue reparse points.
- **Lição**: confirma o ADR-0005. Nunca usar APIs recursivas do .NET para apagar ou percorrer sem controlar reparse points.

### M1 — Medium (corrigido) — Snapshot gravado no thread da UI
`SaveSnapshot` (~10⁵ linhas) congelava a UI. Passou para `Task.Run`.

### M2 — Medium (corrigido) — Composição do donut calculada no thread da UI
O `UsageBreakdown` percorre a árvore toda com glob matching. Passou a assíncrono, com proteção contra mudança de seleção a meio.

### M3 — Medium (corrigido) — Recolha de ficheiros para o Restart Manager sem limite de travessia
Uma cache enorme sem DLLs era percorrida por inteiro. Novo limite: 200 000 entradas visitadas (`MaxVisitedEntries`).

### M4 — Medium (corrigido) — Atribuição não determinística de hardlinks por pasta
O tamanho de cada pasta dependia de qual nome do hardlink era enumerado primeiro. Agora cada pasta mostra o seu conteúdo e o **total** desconta os duplicados físicos. Encontrado por um teste.

### M5 — Medium (aberto) — Sugestões não usam o comando de localização
Se a cache estiver num sítio não standard (ex.: `UV_CACHE_DIR`), a estimativa usa o caminho por defeito e pode não aparecer. O dry-run usa sempre `uv cache dir` e está correto.
**Proposta**: resolver as localizações uma vez no arranque.

### M6 — Medium (aberto) — `SHFileOperationW` não suporta caminhos com mais de 260 caracteres
Itens com caminhos longos falham ao reciclar e ficam reportados como erro (nunca são eliminados de forma silenciosa).
**Proposta**: avaliar `IFileOperation` no spike S3.

### M7 — Medium (aberto) — Meta de performance não medida
500 GB em menos de 5 min continua por verificar (spike S1 num Windows real). O teste de hardlinks em CI exercita o caminho `GetFileInformationByName` e o fallback.

### M8 — Medium (aberto) — Funcionalidades Should/Could por implementar
US-5.3 (arquivos já extraídos) e US-8.1 (helper elevado com vssadmin/DISM). A UI diz isto explicitamente, sem fingir que existem.

### Low
- **L1**: o comando oficial (ex.: `uv cache clean`) atua sobre o que a ferramenta considera a sua cache; a deny-list só valida a localização. Risco residual aceite (ferramenta oficial).
- **L2**: o ecrã Crescimento só mostra `C:\` (as outras unidades ficam para v0.2).
- **L3**: UI e tarefa agendada podem escrever na BD ao mesmo tempo. O SQLite com WAL + `busy_timeout=5000` serializa as escritas; o lock de ficheiro proposto no ADR-0006 não foi necessário.
- **L4**: `.cmd`/`.bat` (ex.: `npm.cmd`) são executados via `CreateProcess`. Não há risco de injeção (CVE-2024-24576) porque os argumentos são constantes da allow-list.
- **L5**: o mapa de blocos é proporcional e não mostra a posição física dos clusters. Está documentado na própria UI.
