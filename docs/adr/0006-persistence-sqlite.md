# ADR-0006 — Persistência em SQLite sem ORM

- Estado: **Aceite** (2026-12-10)

## Contexto
Snapshots históricos (dezenas a centenas de milhares de linhas por snapshot), consultas de diff e um gráfico. Um único utilizador e um único processo escritor (a UI ou o modo headless, nunca os dois ao mesmo tempo).

## Opções
1. **Microsoft.Data.Sqlite + SQL à mão**: leve; o SQL é explícito e auditável.
2. EF Core + SQLite: migrações automáticas, mas é uma dependência pesada, com overhead e sem ganho para ~4 tabelas.
3. Ficheiros JSON por snapshot: os diffs e o gráfico ficam mais lentos e não há consultas.

## Decisão
Opção 1. Modelo em `architecture.md` §5. Migrações SQL embutidas, aplicadas por `PRAGMA user_version` numa transação. `journal_mode=WAL`. Inserção em massa numa transação com comandos preparados. Todas as queries são parametrizadas. Escritas concorrentes (UI + tarefa agendada em modo headless) são serializadas pelo SQLite: `journal_mode=WAL` + `busy_timeout=5000`. *Implementação: o lock de ficheiro adicional proposto inicialmente não foi necessário (ver REVIEW L3).*

## Consequências
- ✅ Testável em Linux (o SQLite é multiplataforma).
- ⚠️ O `e_sqlite3` nativo tem de ser incluído no single-file (`IncludeNativeLibrariesForSelfExtract`). Verificar no walking skeleton.
