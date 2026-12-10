# ADR-0002 — Regras declarativas em JSON com allow-list de comandos

- Estado: **Aceite** (2026-12-10)

## Contexto
As categorias (SAFE/REVIEW/PROTECTED) têm de estar num ficheiro versionado e não hardcoded. Uma regra que execute comandos é um vetor de execução de código se o ficheiro for adulterado (threat T2).

## Opções
1. **JSON + JSON Schema**: `System.Text.Json` nativo, sem dependências; o schema serve para validação no editor e para documentação.
2. YAML: mais legível, mas precisa de uma dependência externa (ex.: YamlDotNet) e tem ambiguidades de tipos.
3. Regras em C#: rejeitado (não é declarativo).

## Decisão
- `rules/rules.v1.json` + `rules/rules.schema.json`, versionados no repositório e **embutidos** no exe.
- Ficheiro opcional `%LOCALAPPDATA%\DiskDoctor\rules.local.json`, que acrescenta ou substitui regras por `id`. Estas regras aparecem marcadas "local" na UI.
- Validação: deserialização tipada + um validador explícito no domínio (campos obrigatórios, enums, padrões, unicidade de `id`). O ficheiro inválido é rejeitado por inteiro, com mensagem PT-PT (sem carregamento parcial).
- `cleanup.method ∈ {command, recycle, none}`. Para `command`, a regra indica **só** `commandId`; o executável e os argumentos vivem numa allow-list compilada:

| commandId | Executável | Argumentos |
|---|---|---|
| `uv.cache-dir` / `uv.cache-clean` | `uv` | `cache dir` / `cache clean` |
| `pip.cache-dir` / `pip.cache-purge` | `pip` | `cache dir` / `cache purge` |
| `npm.cache-dir` / `npm.cache-clean` | `npm` | `config get cache` / `cache clean --force` |
| `dotnet.nuget-locals-clear` | `dotnet` | `nuget locals all --clear` |

- Flags que contornam locks (ex.: `uv cache clean --force`) não existem na allow-list. Um teste garante que nenhuma entrada `uv.*` contém `--force`.
- O executável é resolvido no PATH para um caminho absoluto, que é mostrado no dry-run.

## Consequências
- ✅ Um ficheiro de regras adulterado não consegue executar comandos arbitrários.
- ✅ Acrescentar uma ferramenta nova exige alterar o código (de propósito).
- ⚠️ A expressividade dos padrões fica limitada a globs (`*`, `**`, `?`) e a variáveis de ambiente. Não há regex (simplicidade e previsibilidade).
