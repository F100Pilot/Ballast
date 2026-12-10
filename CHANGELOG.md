# Changelog

Formato: [Keep a Changelog](https://keepachangelog.com/pt-PT/1.1.0/). Versões: [SemVer](https://semver.org/lang/pt-PT/).

## [Unreleased]
### Changed
- Nova direção visual "Premium 3D" (ADR-0009):
  - tema escuro com cartões de vidro, botões em pílula com halo ao passar o rato e ao clicar, e reflexo especular nos cartões;
  - fundo animado (halos e chão de pontos em perspetiva) e menu flutuante;
  - prato holográfico 3D no lugar do donut.
- Os efeitos de movimento desligam com "Mostrar animações" desativado, em alto contraste ou com `DISKDOCTOR_NO_MOTION`.

## [0.1.0] - 2026-12-10
### Added
- Análise paralela de pastas: não segue reparse points *name-surrogate*, ignora ficheiros só na cloud, conta hardlinks à parte (aparente vs. recuperável), com progresso e cancelamento.
- Visão geral dos discos com alerta abaixo de 10% livre, donut de composição e mapa de ocupação em blocos.
- Treemap e árvore navegável; top 50 ficheiros com mais de 1 GB.
- Snapshots em SQLite, comparação entre análises (pastas onde o crescimento se concentra, ficheiros novos) e gráfico do espaço livre.
- Regras declarativas versionadas (`rules/rules.v1.json` + JSON Schema) com allow-list de comandos oficiais.
- Assistente de limpeza anti-acidente: sugestões fundamentadas, dry-run com a lista exata, confirmação por categoria com atraso de 3 s, Reciclagem por defeito e `ELIMINAR` para eliminação permanente.
- Deny-list compilada, canonicalização de caminhos (junctions, nomes 8.3) e revalidação imediatamente antes de cada ação.
- Deteção de bloqueios com Restart Manager + WMI (PID, command line, processo pai); terminação só por confirmação, processo a processo.
- Registo JSONL de todas as ações, incluindo recusas e bloqueios.
- Relatório HTML (autocontido, com CSP) e TXT; análise semanal via `schtasks` e modo `--headless`.
- Modo `--demo` com disco simulado.
- CI: formatação, analyzers, cobertura ≥ 80% no domínio, scan de dependências, testes de integração NTFS e de UI no Windows, e executável único.

### Known limitations
- A medição de WinSxS e dos pontos de restauro (helper elevado, US-8.1) ainda não está implementada.
- A deteção de arquivos já extraídos (US-5.3) ainda não está implementada.
- A meta de performance (500 GB em < 5 min) não está medida: depende do spike S1 em hardware real.
