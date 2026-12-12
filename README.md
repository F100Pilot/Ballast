# DiskDoctor

<img src="docs/assets/icon-512.png" alt="Ícone do DiskDoctor" width="96">

Analisador e limpador de disco para Windows 11, **seguro e repetível**. Mostra o que ocupa o disco, o que cresceu entre análises e sugere limpezas fundamentadas. Nada é apagado sem pré-visualização (dry-run) e sem confirmação explícita por categoria.

- **Análise**: árvore de tamanhos, treemap e ficheiros grandes. Não segue junctions nem symlinks, ignora ficheiros do OneDrive que só existem na cloud e separa o tamanho **aparente** do **recuperável real** (hardlinks: no Windows o `uv` usa hardlinks por defeito).
- **Crescimento**: snapshots em SQLite local, comparação entre análises e evolução do espaço livre. Análise semanal opcional via Agendador de Tarefas.
- **Limpeza segura**:
  - regras declarativas (`rules/rules.v1.json`) com classes SEGURO / REVER / PROTEGIDO;
  - comandos oficiais primeiro (`uv cache clean`, `pip cache purge`, …) e Reciclagem por defeito;
  - deny-list fixa, deteção de processos que bloqueiam a pasta (Restart Manager + command line) e registo JSON de cada ação.
- **Sem admin, sem rede, sem telemetria.** Interface em português (PT-PT).

## Requisitos
- Windows 11 x64.
- Para compilar: [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0).

## Setup (≤ 5 comandos)

```bash
git clone https://github.com/F100Pilot/Ballast.git
```

```bash
cd Ballast
```

```bash
dotnet test --project tests/DiskDoctor.Domain.Tests
```

```bash
dotnet run --project src/DiskDoctor.App -- --demo
```

`--demo` abre a app sobre um disco **simulado** em memória, sem tocar no teu disco. Sem `--demo`, a app analisa as tuas unidades reais.

### Executável único

```bash
dotnet publish src/DiskDoctor.App -c Release -r win-x64 -o publish
```

Gera `publish/DiskDoctor.exe` (self-contained, um só ficheiro). O CI publica-o como artefacto `DiskDoctor-win-x64` em cada push.

## Linha de comandos

| Argumento | Efeito |
|---|---|
| *(nenhum)* | Abre a app com os discos reais. |
| `--demo` | Abre a app com dados simulados (nada é lido nem apagado do disco). |
| `--scan <raiz> --headless` | Analisa sem interface e guarda um snapshot. Usado pela tarefa semanal; **nunca limpa**. Se um disco tiver menos de 10 % livre, mostra uma notificação do Windows. |
| `--scan <raiz> --headless --benchmark` | Igual, mas à velocidade máxima (sem modo de fundo), para medir o desempenho. O resultado fica em `logs\perf.jsonl`. |
| `--elevated-probe <pipe>` | Uso interno: o processo auxiliar elevado da secção Sistema. Recusa quaisquer outros argumentos. |

## Como apagar ficheiros
Há duas formas, e ambas passam pelo mesmo assistente seguro: lista exata, deny-list, verificação de processos, "Revi a lista", 3 s de espera e Reciclagem por defeito.

1. **Sugestões** (Limpeza, Ctrl+6): caches, temporários, Downloads antigos… Marca as categorias e carrega em **Pré-visualizar (dry-run)**.
2. **A tua escolha** (Análise, Ctrl+2, Ficheiros grandes, Ctrl+3, ou Duplicados, Ctrl+4):
   1. seleciona pastas ou ficheiros na tabela (Ctrl/Shift + clique);
   2. carrega em **Limpar seleção (n)…**;
   3. o assistente abre no passo **Rever**, com os itens já marcados;
   4. revê a lista, avança para **Confirmar**, marca **"Revi a lista…"**, espera 3 s e carrega em **Mover para a Reciclagem**.

As pastas do sistema (Windows, Program Files, raízes de perfis…) nunca são apagadas, mesmo que as selecionares. Ficam na lista de excluídos e a recusa fica registada.

## Atalhos
`Ctrl+1…8` mudam de secção · `F5` analisa · `Esc` cancela a análise ou volta atrás no assistente · `Backspace` sobe um nível na árvore.

## Dados locais
Ficam todos em `%LOCALAPPDATA%\DiskDoctor\`. Podes mudar a pasta com a variável de ambiente `DISKDOCTOR_DATA_DIR`.

| Ficheiro | Conteúdo |
|---|---|
| `diskdoctor.db` | Snapshots (SQLite). |
| `logs\actions-AAAAMM.jsonl` | Uma linha por ação de limpeza: o quê, quanto, quando e resultado. Nunca o conteúdo dos ficheiros. |
| `rules.local.json` | *(opcional)* Regras próprias, que se juntam às embutidas. Se forem inválidas, são ignoradas por inteiro. |
| `reports\` | Relatórios HTML/TXT exportados. |
| `logs\perf.jsonl` | Uma linha por análise: duração, ficheiros, bytes, ficheiros/s e estimativa para 500 GB. Sem nomes de ficheiros. |

## Desempenho e consumo
- **Memória da análise**: limitada pelo número de pastas, não de ficheiros.
- **Paralelismo**: limitado (2–8 threads), para o PC continuar fluido durante a análise.
- **Análise agendada**: corre em modo de fundo do Windows (prioridade baixa de CPU e disco).
- **Medir no teu PC** (objetivo: 500 GB em menos de 5 min): a barra de estado mostra o ritmo e a estimativa no fim de cada análise; para uma medição limpa, corre `DiskDoctor.exe --headless --benchmark --scan C:\` e vê a última linha de `%LOCALAPPDATA%\DiskDoctor\logs\perf.jsonl`.
- **Animações**: a 24 fps, param quando a janela não está em foco ou está minimizada, e desligam por completo com "Mostrar animações" desativado nas definições do Windows.

## Segurança (resumo)
- **Deny-list compilada** (Windows, Program Files, pagefile, raízes de perfis, …), aplicada ao caminho pedido **e** ao caminho real (junctions resolvidos) imediatamente antes de cada ação.
- **Comandos externos só por id**, de uma allow-list no código, sem shell. Flags que contornam locks (`uv cache clean --force`) não existem na allow-list.
- **Anti-acidente**:
  - nada vem pré-selecionado;
  - os itens REVER são marcados um a um;
  - o botão de executar só fica ativo 3 s depois de confirmares que reviste a lista;
  - a eliminação permanente exige escrever `ELIMINAR`.
- **Admin só a pedido**: a medição de pontos de restauro e WinSxS corre num processo elevado à parte, que aceita apenas um nome de pipe aleatório, corre dois comandos fixos de leitura (`vssadmin list shadowstorage`, `DISM /AnalyzeComponentStore`) e termina (ADR-0007).
- **Duplicados e arquivos**: o conteúdo dos ficheiros é lido só para calcular hashes ou listar arquivos, nunca é guardado nem registado. O 7-Zip só é usado a partir da pasta de instalação padrão, nunca do PATH.
- **Bloqueios**: mostra PID, command line e processo pai. Só termina um processo depois de duas confirmações, para esse processo.

Detalhes: [`docs/architecture.md`](docs/architecture.md) (threat model §9) e [`docs/adr/`](docs/adr/).

## Desenvolvimento

| | |
|---|---|
| Requisitos | [`docs/PRD.md`](docs/PRD.md) |
| Arquitetura e ADRs | [`docs/architecture.md`](docs/architecture.md), [`docs/adr/`](docs/adr/) |
| UI/UX | [`docs/ui-design.md`](docs/ui-design.md), [`docs/wireframes.md`](docs/wireframes.md) |
| Backlog e DoD | [`docs/BACKLOG.md`](docs/BACKLOG.md) |
| Revisão | [`docs/REVIEW.md`](docs/REVIEW.md) |

Estrutura:

```
src/DiskDoctor.Domain                  regras de negócio puras (net10.0, testadas em Linux e Windows)
src/DiskDoctor.Persistence             SQLite + registo JSONL
src/DiskDoctor.Infrastructure.Windows  Win32: enumeração, hardlinks, Restart Manager, Reciclagem, schtasks
src/DiskDoctor.App                     WPF (MVVM), gráficos, modo demo e headless
tests/*                                unitários, integração NTFS (Windows) e UI (renderização para PNG)
```

O CI (`.github/workflows/ci.yml`) corre:
- em **Linux**: formatação, analyzers com warnings como erros, testes do domínio com cobertura ≥ 80% e scan de dependências;
- em **Windows**: testes de integração NTFS, testes de UI com capturas de ecrã (artefacto `ui-screenshots`) e publicação do executável único.

## Licença
Uso pessoal. Sem licença open-source definida.
