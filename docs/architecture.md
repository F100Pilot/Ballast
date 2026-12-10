# DiskDoctor — Arquitetura

Estado: **proposta, a aguardar aprovação** (gate da Fase 2).
Decisões detalhadas em [`docs/adr/`](adr/). Wireframes em [`wireframes.md`](wireframes.md).

## 1. Resumo

- Uma app de desktop **.NET 10 (LTS) + WPF**, distribuída como **um único `.exe`** self-contained (ADR-0001).
- Corre sempre **sem admin** (`asInvoker`). A elevação só acontece a pedido, num processo auxiliar com comandos fixos (ADR-0007).
- Arquitetura em camadas (ports & adapters): **domínio puro multiplataforma** (testável em qualquer SO, com TDD) + **adaptadores Windows** (Win32/COM/WMI) + **UI WPF (MVVM)**.
- Sem rede, sem telemetria. Todos os dados ficam em `%LOCALAPPDATA%\DiskDoctor\`.

## 2. C4 — Nível 1 (Contexto)

```mermaid
flowchart TB
    user["👤 Paulo<br/>(único utilizador)"]
    dd["<b>DiskDoctor</b><br/>Analisa, explica o crescimento<br/>e limpa o disco com segurança"]
    fs[("Sistema de ficheiros NTFS<br/>C:, D:, ...")]
    win["Windows<br/>Restart Manager · Shell (Reciclagem)<br/>WMI · Task Scheduler · UAC"]
    tools["Ferramentas de dev<br/>uv · pip · npm · hf · dotnet"]
    sys["Ferramentas de sistema (admin)<br/>vssadmin · DISM"]

    user -->|"analisa, revê, confirma"| dd
    dd -->|"enumera (só leitura)<br/>recicla após confirmação"| fs
    dd -->|"APIs Win32/COM"| win
    dd -->|"executa comandos oficiais de limpeza<br/>(lista fixa, sem shell)"| tools
    dd -->|"só medição, via helper elevado"| sys
```

Fronteiras de confiança: o utilizador (confiável), o **ficheiro de regras local** (semi-confiável e validado), os **nomes e conteúdos do filesystem** (não confiáveis: podem conter caracteres hostis) e o **output das ferramentas externas** (não confiável, tratado como texto).

## 3. C4 — Nível 2 (Containers)

```mermaid
flowchart TB
    user["👤 Paulo"]

    subgraph exe["DiskDoctor.exe (single-file, .NET 10, asInvoker)"]
        ui["<b>UI WPF (modo interativo)</b><br/>MVVM, PT-PT, acessível"]
        headless["<b>Modo headless</b><br/>--scan --headless<br/>(chamado pelo Task Scheduler)"]
        core["<b>Domínio</b> (net10.0, puro)<br/>Scanner · Regras · Planeador de limpeza<br/>Deny-list · Diff de snapshots · Relatórios"]
        infra["<b>Adaptadores Windows</b> (net10.0-windows)<br/>Enumerador Win32 · Link count<br/>Restart Manager · WMI · Reciclagem<br/>Command runner · schtasks"]
        persist["<b>Persistência</b> (net10.0)<br/>Microsoft.Data.Sqlite"]
    end

    helper["<b>DiskDoctor.exe --elevated-probe</b><br/>(mesmo binário, processo elevado via UAC)<br/>só vssadmin + DISM"]
    db[("diskdoctor.db<br/>SQLite")]
    log[("logs/actions-YYYYMM.jsonl<br/>log de ações")]
    rules[["rules.v1.json (embutido)<br/>+ rules.local.json (opcional)"]]
    sched["Windows Task Scheduler"]

    user --> ui
    ui --> core
    headless --> core
    core --> infra
    core --> persist
    persist --> db
    infra --> log
    core --> rules
    infra -->|"schtasks.exe /Create"| sched
    sched -->|"semanal"| headless
    ui -->|"ShellExecute runas<br/>+ named pipe (ACL do utilizador)"| helper
```

### Projetos (.NET)

| Projeto | TFM | Responsabilidade | Testes |
|---|---|---|---|
| `DiskDoctor.Domain` | `net10.0` | Modelos e algoritmos puros: agregação da árvore, top N, hardlinks/recuperável, matching de regras, classificação, plano de dry-run, deny-list e canonicalização lógica, diff de snapshots, deteção de arquivos extraídos, construção de relatórios. Define *ports* (interfaces). | Unitários (TDD, ≥ 80%), correm em Linux e Windows |
| `DiskDoctor.Persistence` | `net10.0` | Repositório SQLite, migrações (`PRAGMA user_version`) | Integração com SQLite em ficheiro temporário |
| `DiskDoctor.Infrastructure.Windows` | `net10.0-windows` | Implementação dos ports com Win32/COM/WMI (CsWin32 + System.Management) | Integração com o filesystem real em diretório temporário (CI Windows) |
| `DiskDoctor.App` | `net10.0-windows` | WPF, MVVM sem framework externo, composição (DI manual), modo headless, `--elevated-probe` | Smoke + testes de ViewModel |

Regra de dependências: `App → Infrastructure.Windows → Domain ← Persistence`. O **Domain não referencia nada de Windows nem de I/O**. É um teste de arquitetura (reflexão sobre as referências dos assemblies).

### Ports principais (Domain)

| Port | Implementação Windows | Notas |
|---|---|---|
| `IDirectoryReader` | `Win32DirectoryReader` (`FindFirstFileExW`, `FindExInfoBasic`, `FIND_FIRST_EX_LARGE_FETCH`) | Devolve nome, atributos, tamanho, datas e reparse tag |
| `IFileIdentityProvider` | `GetFileInformationByName(FileStatBasicByNameInfo)` → fallback `CreateFileW` + `GetFileInformationByHandle` | Número de links, File ID, volume |
| `ILockDetector` | Restart Manager + WMI `Win32_Process` | ADR-0004 |
| `IRecycler` | `IFileOperation` (COM) | ADR-0005 |
| `ICommandRunner` | `Process` com `UseShellExecute=false` e `ArgumentList` | Só comandos da allow-list (ADR-0002) |
| `IPathCanonicalizer` | `GetFinalPathNameByHandleW` + `GetLongPathNameW` | Resolve 8.3, junctions e `\\?\` antes da deny-list |
| `IClock`, `IActionLog`, `ISnapshotStore`, `IScheduler` | — | Injeção para testes |

## 4. Fluxos principais

### 4.1 Análise
1. A UI pede `ScanAsync(root, options, IProgress, CancellationToken)`.
2. O scanner percorre os diretórios em paralelo (grau = nº de cores), sem recursão em reparse points *name-surrogate* (ADR-0003).
3. Para cada ficheiro: ignora-o se for só cloud (`OFFLINE` | `RECALL_ON_DATA_ACCESS`); senão obtém o número de links e o File ID.
   - aparente: soma, com dedupe por (volume, File ID) se links > 1;
   - recuperável: soma só se links == 1.
4. Cada nó mantém os totais e um heap com o top N de ficheiros; os restantes ficam em "outros". A memória é limitada.
5. No fim (sem cancelamento): roll-up, classificação pelas regras e gravação do snapshot.

### 4.2 Limpeza
```mermaid
sequenceDiagram
    actor U as Paulo
    participant UI
    participant P as CleanupPlanner (Domain)
    participant D as DenyList (Domain)
    participant L as LockDetector
    participant X as Executor (Recycle/Command)
    participant Log as ActionLog

    U->>UI: seleciona categorias
    UI->>P: BuildPlan(categorias)
    P->>D: Check(cada item, caminho canónico)
    D-->>P: permitido / recusado
    P-->>UI: Plano dry-run (itens, bytes, classificação, recusas)
    Note over P,Log: recusas da deny-list → Log "denied"
    U->>UI: confirma a categoria A
    UI->>L: FindLockers(alvos de A)
    alt existem processos
        L-->>UI: PID, nome, command line, pai
        UI-->>U: bloqueado: nada apagado
        Note over UI,Log: Log "blocked"
    else livre
        UI->>D: revalidar imediatamente antes (TOCTOU)
        UI->>X: executar (reciclar | comando oficial)
        X-->>Log: resultado por item
    end
```

## 5. Modelo de dados (SQLite)

```mermaid
erDiagram
    snapshot ||--o{ folder_size : contains
    snapshot ||--o{ large_file : contains
    snapshot ||--o{ drive_sample : records
    snapshot {
        INTEGER id PK
        TEXT root
        TEXT started_utc
        TEXT finished_utc
        TEXT status "completed"
        INTEGER file_count
        INTEGER apparent_bytes
        INTEGER reclaimable_bytes
        INTEGER cloud_only_skipped
        INTEGER access_denied_count
        TEXT app_version
        TEXT rules_version
    }
    folder_size {
        INTEGER snapshot_id FK
        TEXT path "PK(snapshot_id, path)"
        INTEGER depth
        INTEGER apparent_bytes
        INTEGER reclaimable_bytes
        INTEGER file_count
    }
    large_file {
        INTEGER snapshot_id FK
        TEXT path
        INTEGER size_bytes
        TEXT modified_utc
        INTEGER link_count
    }
    drive_sample {
        INTEGER id PK
        INTEGER snapshot_id FK "nullable"
        TEXT captured_utc
        TEXT drive
        INTEGER total_bytes
        INTEGER free_bytes
    }
```

- Migrações: scripts SQL embutidos e numerados; `PRAGMA user_version` indica a versão; aplicadas numa transação no arranque.
- `folder_size` até à profundidade 6 (configurável); `large_file` ≥ 100 MB.
- Queries sempre parametrizadas.
- Backup: a BD é um ficheiro único. O relatório TXT/HTML serve também de registo legível.

## 6. Regras (formato e catálogo inicial)

Formato: JSON + JSON Schema (ADR-0002). Exemplo:

```json
{
  "schemaVersion": 1,
  "rulesVersion": "1.0.0",
  "rules": [
    {
      "id": "dev.uv.cache",
      "name": "Cache do uv",
      "classification": "SAFE",
      "locate": { "command": "uv.cache-dir", "fallbackPaths": ["%LOCALAPPDATA%\\uv\\cache"] },
      "explanation": "Pacotes Python descarregados e compilados pelo uv. ...",
      "regeneration": "O uv volta a descarregar os pacotes quando forem precisos.",
      "notes": "No Windows o uv usa hardlinks por defeito: parte do espaço pode estar partilhada com venvs e não ser libertado.",
      "cleanup": { "method": "command", "commandId": "uv.cache-clean", "fallback": "none" }
    }
  ]
}
```

Catálogo inicial (os caminhos são os defaults documentados; quando a ferramenta existe, pergunta-se a localização à própria ferramenta):

| id | Classif. | Localização | Limpeza |
|---|---|---|---|
| `dev.uv.cache` | SAFE | `uv cache dir` · `%LOCALAPPDATA%\uv\cache` | `uv cache clean` |
| `dev.pip.cache` | SAFE | `pip cache dir` · `%LOCALAPPDATA%\pip\Cache` | `pip cache purge` |
| `dev.npm.cache` | SAFE | `npm config get cache` · `%LOCALAPPDATA%\npm-cache` | `npm cache clean --force` |
| `dev.hf.cache` | SAFE | `%HF_HOME%\hub` · `%USERPROFILE%\.cache\huggingface\hub` | Reciclagem (o `hf cache rm/prune` fica para v1.x, após confirmar as flags na versão instalada) |
| `dev.torch.cache` | SAFE | `%TORCH_HOME%` · `%USERPROFILE%\.cache\torch` | Reciclagem |
| `dev.nuget.cache` | SAFE | `%USERPROFILE%\.nuget\packages`, `%LOCALAPPDATA%\NuGet\v3-cache` | `dotnet nuget locals all --clear` · fallback: Reciclagem |
| `dev.cargo.cache` | SAFE | `%CARGO_HOME%\registry\{cache,src}` · `%USERPROFILE%\.cargo\registry\...` | Reciclagem |
| `os.temp` | SAFE | `%TEMP%` (só itens com > 24 h) | Reciclagem |
| `os.crashdumps` | SAFE | `%LOCALAPPDATA%\CrashDumps\*.dmp`, `C:\ProgramData\Microsoft\WDF\*.hdmp` | Reciclagem (WDF pode exigir admin → reportado) |
| `vendor.nvidia.installer-cache` | SAFE | **a confirmar (Q1)**; desativada até lá | Reciclagem |
| `user.downloads.old` | REVIEW | `%USERPROFILE%\Downloads`, mtime > 90 dias | Reciclagem |
| `user.archives.extracted` | REVIEW | Arquivos com uma pasta irmã equivalente (US-5.3) | Reciclagem |
| `app.outlook.ost` | REVIEW | `%LOCALAPPDATA%\Microsoft\Outlook\*.ost` | **Sem limpeza**: só sugestão |
| `dev.android.system-images` | REVIEW | `%ANDROID_HOME%\system-images` · `%LOCALAPPDATA%\Android\Sdk\system-images` | Reciclagem por imagem |
| `os.profiles.stale` | REVIEW | `C:\Users\*` (A3) | **Sem limpeza**: só sugestão (requer admin e as ferramentas do sistema) |
| `os.windows` | PROTECTED | `%WINDIR%` (inclui WinSxS) | — |
| `os.program-files` | PROTECTED | `%ProgramFiles%`, `%ProgramFiles(x86)%`, `%ProgramData%\Microsoft\Windows` | — |
| `os.pagefile` / `os.hiberfil` / `os.swapfile` | PROTECTED | `?:\pagefile.sys`, `?:\hiberfil.sys`, `?:\swapfile.sys` | — |
| `vm.vhdx` | PROTECTED | `**\*.vhdx`, `**\*.vhd` | — (sugestão: compactar) |
| `app.vm-bundles` | PROTECTED | `**\vm_bundles\**` | — |

## 7. Deny-list (compilada, não configurável)

Definida em código (`DenyList.cs`) e testada. Há dois tipos de entrada:

| Tipo | Recusa o item X quando… | Entradas |
|---|---|---|
| `Subtree` | X **é** P, X está **dentro** de P, ou X **contém** P | `%WINDIR%` · `%ProgramFiles%` · `%ProgramFiles(x86)%` · `%ProgramW6432%` · `%ProgramData%\Microsoft\Windows` · `C:\Boot` · `C:\Recovery` · `C:\System Volume Information` · `?:\$Recycle.Bin` · `?:\pagefile.sys` · `?:\hiberfil.sys` · `?:\swapfile.sys` · pasta de dados da app |
| `Node` | X **é** P ou X **contém** P (pode-se limpar *dentro* de P) | raízes de volume (`C:\`) · `%ProgramData%` · `%ProgramData%\Microsoft` · `C:\Users` · cada raiz de perfil · `%USERPROFILE%\{Documents,Desktop,Pictures,Downloads,AppData,AppData\Local,AppData\Roaming}` · raízes `OneDrive*` |

Assim a regra `os.crashdumps` pode reciclar `C:\ProgramData\Microsoft\WDF\*.hdmp`, mas nunca `C:\ProgramData\Microsoft`, nem nada dentro de `%ProgramData%\Microsoft\Windows`. A comparação é feita sobre o caminho canónico, sem distinguir maiúsculas de minúsculas (ADR-0005).

## 8. Erros, logging e configuração

- **Erros**: os adaptadores convertem códigos Win32 em `Result<T, DiskError>` tipados; exceções só para bugs. A UI mostra mensagens em PT-PT, com o código técnico em "Detalhes".
- **Log de ações** (requisito funcional): JSONL append-only, uma linha por ação. Campos: `ts`, `actionId`, `ruleId`, `path`, `method`, `estimatedBytes`, `freedBytes`, `result` (`recycled|deleted|command_ok|command_failed|denied|blocked|skipped|error`), `errorCode`, `appVersion`. **Nunca** o conteúdo dos ficheiros.
- **Log de diagnóstico**: JSONL separado, com níveis e rotação por tamanho; sem conteúdo de ficheiros.
- **Configuração**: `settings.json` em `%LOCALAPPDATA%\DiskDoctor\`. Variável de ambiente `DISKDOCTOR_DATA_DIR` para mudar a pasta de dados (testes e CI). A deny-list não é configurável.

## 9. Threat model (STRIDE, top 5)

Ativos: os dados do utilizador (não apagar o que não deve), a integridade do sistema e a privacidade dos nomes de ficheiros.

| # | STRIDE | Ameaça | Mitigações | Teste |
|---|---|---|---|---|
| T1 | **E**levation of privilege | O helper elevado é manipulado (argumentos, output path ou pipe) para executar código ou escrever como admin | O helper aceita **só** o nome de um pipe; executa 2 comandos fixos com caminhos absolutos em `%WINDIR%\System32`; sem shell; devolve dados por named pipe com ACL restrita ao SID do utilizador; não escreve em ficheiros; termina no fim; o output é parseado como texto não confiável | Unitário: rejeita argumentos extra; parser robusto a lixo |
| T2 | **T**ampering → execução | Um `rules.local.json` adulterado define um comando arbitrário ou classifica dados pessoais como SAFE | As regras referem comandos só por **id** de uma allow-list compilada (`uv.cache-clean` → `uv` + `["cache","clean"]`); o executável é resolvido para um caminho absoluto e mostrado no dry-run; deny-list acima de tudo; as regras locais aparecem marcadas "local"; validação com JSON Schema e rejeição total se forem inválidas | Unitário: `commandId` desconhecido → regra rejeitada |
| T3 | **T**ampering / **E** | Bypass da deny-list por nomes curtos 8.3 (`PROGRA~1`), `..`, `\\?\`, maiúsculas, junction trocada entre a verificação e o delete (TOCTOU) | Canonicalização (`GetFinalPathNameByHandleW`); verificação no caminho pedido **e** no final; revalidação imediatamente antes de cada item; itens que são reparse points são excluídos da limpeza; a Reciclagem não segue links | **Teste crítico** com junction → pasta protegida; testes de 8.3 e case |
| T4 | **T**ampering (injeção) | Um nome de ficheiro com HTML/JS injeta script no relatório HTML aberto no browser | Encoding HTML de todo o texto dinâmico; relatório sem JS; CSP `default-src 'none'; style-src 'unsafe-inline'` em `<meta>` | Unitário com `<script>` e `&` em nomes |
| T5 | **D**enial of service | Árvores patológicas (milhões de ficheiros, caminhos > 32k, profundidade extrema) esgotam a memória ou bloqueiam a UI | Top N por nó com heap limitado; limite de profundidade (1024); timeouts nas chamadas de processo; cancelamento cooperativo; análise fora do UI thread | Integração: 100k ficheiros com memória limitada; cancelamento < 2 s |

Ameaças residuais (aceites ou de baixo impacto): **S** (um processo malicioso com o nome `uv.exe` aparece na lista de bloqueios; mitigação: mostrar o caminho completo do executável antes de qualquer "terminar"); **R** (mitigado pelo log JSONL de todas as ações, incluindo recusas); **I** (os caminhos ficam na BD, nos logs e nos relatórios dentro de `%LOCALAPPDATA%`, com o ACL por defeito do perfil; sem rede).

## 10. UI/UX

- Shell com navegação lateral: **Discos · Análise · Ficheiros grandes · Crescimento · Limpeza · Sistema · Relatórios**.
- MVVM; todas as operações longas são `async` com `CancellationToken`.
- Acessibilidade: `AutomationProperties.Name` em todos os controlos interativos, ordem de tabulação lógica, atalhos (`Ctrl+1..7` para as secções, `F5` para analisar, `Esc` para cancelar), estados comunicados com texto e ícone além da cor, e alto contraste do Windows respeitado (cores do sistema, sem cores hardcoded nos estados críticos).
- Wireframes: [`wireframes.md`](wireframes.md).

## 11. Restrições de desenvolvimento e verificação

- O ambiente onde o código é escrito é Linux: os projetos `net10.0` (Domain, Persistence) são compilados e testados aqui; os projetos `net10.0-windows` compilam com `EnableWindowsTargeting=true`, mas **só são executados e testados no CI `windows-latest`**.
- **Spikes obrigatórios antes do MVP** (precisam de Windows real; os resultados ficam nos ADRs):
  - S1: benchmark da análise (ADR-0003);
  - S2: Restart Manager com uma cache aberta por `uv run` (ADR-0004);
  - S3: comportamento da Reciclagem com itens maiores do que a quota (ADR-0005);
  - S4: `schtasks` sem admin (ADR-0008).
