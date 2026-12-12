# Changelog

Formato: [Keep a Changelog](https://keepachangelog.com/pt-PT/1.1.0/). Versões: `MAJOR.MINOR.PATCH.BUILD`. As três primeiras partes seguem [SemVer](https://semver.org/lang/pt-PT/); BUILD é o número do build de CI.

## [Unreleased]

## [0.3.0] - 2026-12-12
### Added
- **Itens de sistema (US-8.1/8.2)**: em Sistema, "Analisar itens de sistema (requer admin)" mede os pontos de restauro (vssadmin) e o WinSxS (DISM).
  - Só esta medição pede elevação (UAC), num processo à parte que corre os dois comandos em modo de leitura e termina. A app continua sem admin.
  - Mostra o espaço usado, o recuperável e sugestões em texto. A app não aplica nenhuma, e o texto original do Windows fica disponível em "Detalhes".
- **Arquivos já extraídos (US-5.3)**: um `.zip` (ou `.7z`/`.rar`, se o 7-Zip estiver instalado) cujo conteúdo completo, com os mesmos nomes e tamanhos, já existe na pasta ao lado aparece em Limpeza como sugestão REVER.
- **Duplicados** (nova secção, Ctrl+4): ficheiros com conteúdo igual numa pasta, confirmados por tamanho e SHA-256.
  - Hardlinks e ficheiros só na nuvem nunca contam como cópias.
  - Uma cópia de cada grupo fica sempre por selecionar. "Selecionar cópias" mantém a mais antiga.
  - As cópias escolhidas seguem para o assistente de limpeza.
- **Alerta com a app fechada**: a análise semanal agendada mostra uma notificação do Windows se algum disco tiver menos de 10 % livre.
- **Exportar CSV** em Ficheiros grandes e em Crescimento (separador `;`, UTF-8; protegido contra fórmulas).
- **Desempenho medido**: no fim de cada análise, a barra de estado mostra ficheiros/s, MB/s e a estimativa para 500 GB. Cada análise fica registada em `logs\perf.jsonl`. `--headless --benchmark --scan <raiz>` mede à velocidade máxima.
- **Release no GitHub**: ao criar uma tag `vX.Y.Z`, o CI publica o executável em zip com as notas desta secção.

### Changed
- Atalhos: Duplicados é Ctrl+4; Crescimento, Limpeza, Sistema e Relatórios passam a Ctrl+5…8.

### Added (já disponível nos builds 0.2.0.x)
- **Limpeza por seleção manual**: seleciona pastas ou ficheiros na Análise ou em Ficheiros grandes e carrega em "Limpar seleção (n)…". Os itens entram no mesmo assistente seguro: deny-list, bloqueios, confirmação com atraso e Reciclagem.
- **Treemap colorido por Tipo (por defeito), Idade ou Categoria**, com seletor e legenda.
  - **Tipo**: vídeo, imagens, áudio, arquivos, programas, jogos/3D, código/modelos, documentos e discos virtuais, com uma barra que mostra a mistura de tipos em cada bloco.
  - **Idade**: última alteração, dos últimos 30 dias a mais de 2 anos.
- Gradiente de profundidade nos blocos do treemap.
- Se escolheres uma pasta pessoal inteira (por exemplo Vídeos ou Downloads), ela fica excluída com a indicação "Só o conteúdo pode ser limpo: entra na pasta e seleciona os itens".
- **Análise**: o seletor de unidade mostra o nome e o espaço livre de cada disco, e deixa de permitir selecionar texto com o rato. Para analisar uma pasta concreta há o botão "Escolher pasta…", que abre o seletor de pastas do Windows.
- **Crescimento**: seletor da unidade ou pasta analisada. Por defeito abre na última analisada (antes estava fixo no C:).
- Percentagens em mais ecrãs:
  - **Análise**: coluna "%" (peso na pasta atual), percentagem nos blocos do treemap e "% do disco" no resumo da pasta;
  - **Ficheiros grandes**: coluna "% do disco";
  - **Limpeza**: percentagem do disco que cada sugestão recupera.
- Percentagens muito pequenas aparecem como "< 0,1 %".
- **Atualização em tempo real**:
  - capacidade dos discos (livre, usado, %, alerta < 10 %) lida a cada 2 s, sem piscar e mantendo a seleção; pausa com a janela minimizada; discos ligados ou retirados aparecem e desaparecem;
  - ficheiros e pastas apagados (pelo DiskDoctor ou por outro programa, por exemplo o Explorador) saem da Análise, de Ficheiros grandes, das sugestões e dos totais sem nova análise. Se a pasta aberta for apagada, a Análise sobe para a pasta mais próxima que ainda existe.

### Fixed
- Textos pretos ilegíveis no fundo escuro (por exemplo os caminhos de "Onde o espaço mudou"): todos os textos herdam agora a cor clara do tema.
- Os seletores de comparação de Crescimento mostravam "SnapshotOption { Header… }" em vez da data.

## [0.2.0] - 2026-12-11
### Performance
- Análise com memória limitada: só os ficheiros que entram no top 20 da pasta, ou que são grandes, ficam guardados. Guardam o nome e partilham o caminho da pasta, por isso a memória deixa de crescer com o número de ficheiros.
- Paralelismo da análise limitado a 2–8 threads; o glob das regras rejeita pelo prefixo literal sem alocar.
- A análise agendada corre em modo de fundo do Windows (prioridade baixa de CPU e I/O).
- As animações correm a 24 fps com pincéis em cache, e pausam quando a janela perde o foco ou é minimizada.
- A lista do dry-run é virtualizada, para milhares de itens.
- O executável é publicado com ReadyToRun, para um arranque mais rápido.

### Fixed
- Cartões das unidades com texto sobreposto quando há muitas unidades. Os cartões passam a ter largura fixa e a ir para a linha seguinte; o texto encolhe com reticências em vez de se sobrepor (com teste de regressão).
- Caixa de seleção (ComboBox) com aspeto nativo claro: tem agora um template escuro próprio.
- Barra de título clara: fica em modo escuro, na cor da app.

### Added
- Ícone da aplicação (cubo isométrico) no executável, na janela e na barra de tarefas. Gerado por `scripts/make_icon.py`.
- Versão no formato `MAJOR.MINOR.PATCH.BUILD`, em que BUILD é o número do build de CI.
- O CI apaga automaticamente os runs e artefactos antigos depois de cada build verde na `main`.
- Instância única da app interativa.
- Registo local de erros inesperados (`logs/app-errors.jsonl`, com rotação a 1 MB), sem conteúdo de ficheiros.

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
