# DiskDoctor — Backlog

## Definition of Ready
- A story tem critérios Given/When/Then no PRD.
- As dependências (ports, ADR) existem.
- Cabe em ≤ 1 dia de trabalho.

## Definition of Done
1. Código com analyzers sem warnings (`TreatWarningsAsErrors`) e formatação verificada (`dotnet format --verify-no-changes`).
2. Testes escritos com o código (TDD no domínio): unitários + integração quando toca no filesystem, SQLite ou Win32.
3. Cada critério de aceitação coberto tem um teste com o id da story no nome ou num `Trait`.
4. Cobertura do domínio ≥ 80% (linhas).
5. Auto-review feito: sem achados Critical/High abertos.
6. CI verde (Linux + Windows); `dotnet list package --vulnerable` sem High/Critical.
7. Documentação atualizada (README, ADR, CHANGELOG).

## Estado (v0.3.0)
✅ Milestones 0, 1 e 2 concluídos (2.4 incluído) · Milestone 3: 3.1 ✅ (US-8.1/8.2), 3.3 ✅ · Extra: duplicados, alerta com a app fechada, CSV, release automática · Spike S1 (desempenho): instrumentado, falta medir em hardware real

## Estado anterior (v0.1.0)
✅ Milestones 0 e 1 concluídos · Milestone 2: 2.1, 2.2, 2.3 ✅, 2.4 ⏳, 2.5 ✅ (só sugestão) · Milestone 3: ⏳ · Spikes S1–S4: ⏳ (precisam de Windows real; S2/S3 parcialmente cobertos pelos testes de integração no CI)

## Milestone 0 — Walking skeleton
| # | Tarefa | Story |
|---|---|---|
| 0.1 | Solução, `Directory.Build.props`, central package management, `.editorconfig`, `global.json` | — |
| 0.2 | Projetos Domain/Persistence/Infrastructure.Windows/App + projetos de teste | — |
| 0.3 | CI GitHub Actions: Linux (domínio + persistência) e Windows (tudo + publicação single-file + capturas de UI) | — |
| 0.4 | Fluxo ponta-a-ponta: ecrã Discos com `DriveInfo` + alerta < 10% | US-1.1 |

## Milestone 1 — MVP
| # | Tarefa | Story |
|---|---|---|
| 1.1 | Ports do filesystem + scanner paralelo com top N, cancelamento e progresso | US-2.1, US-2.5 |
| 1.2 | Reparse points name-surrogate (teste crítico junction → pai) | US-2.2 |
| 1.3 | Cloud-only (OFFLINE / RECALL_ON_DATA_ACCESS) | US-2.3 |
| 1.4 | Hardlinks: dedupe + recuperável (teste crítico) | US-2.4 |
| 1.5 | Ficheiros grandes (≥ 1 GiB, top 50) | US-3.1 |
| 1.6 | Regras: modelo, JSON Schema, loader/validator, glob, allow-list de comandos | US-5.1, US-5.2 |
| 1.7 | Deny-list + normalização de caminhos (teste crítico) | US-6.5 |
| 1.8 | Planner de dry-run + motor de sugestões + avisos | US-6.1, US-10.2 |
| 1.9 | Executor seguro: deny-list → bloqueios → revalidação → reciclar/comando → log | US-6.2–6.6, US-7.1 |
| 1.10 | Snapshots SQLite + diff | US-4.1, US-4.2 |
| 1.11 | Adaptadores Win32: enumerador, identidade, canonicalizador, Restart Manager + WMI, Reciclagem, comandos | ADR-0003/4/5 |
| 1.12 | Layouts: treemap squarified, mapa de blocos, composição por grupo | US-10.1 |
| 1.13 | UI: design system, shell, Discos, Análise, Ficheiros grandes, Crescimento, Limpeza (assistente), Bloqueios | US-10.1–10.3, US-7.2 |
| 1.14 | Teste crítico de bloqueio (processo filho com ficheiro aberto) | US-7.1 |

## Milestone 2 — Iteração 1 (Should)
| # | Tarefa | Story |
|---|---|---|
| 2.1 | Gráfico de espaço livre + tabela | US-4.3 |
| 2.2 | Agendamento semanal (schtasks) + modo headless | US-4.4 |
| 2.3 | Relatório HTML/TXT | US-9.1 |
| 2.4 | Arquivos já extraídos (.zip nativo; .7z/.rar via 7z.exe se existir) | US-5.3 |
| 2.5 | Perfis antigos (só sugestão) | US-5.2 |

## Milestone 3 — Iteração 2 (Could)
| # | Tarefa | Story |
|---|---|---|
| 3.1 | Helper elevado (vssadmin/DISM) + sugestões de sistema | US-8.1, US-8.2 |
| 3.2 | Tamanho alocado (compressão/sparse) | — |
| 3.3 | Tema escuro | — |

## Spikes (precisam de Windows real)
| # | Spike | ADR |
|---|---|---|
| S1 | Benchmark da análise (500 GB) | 0003 |
| S2 | Restart Manager vs. `uv run` / `uvx` | 0004 |
| S3 | Reciclagem com um item maior do que a quota | 0005 |
| S4 | schtasks sem admin | 0008 |
