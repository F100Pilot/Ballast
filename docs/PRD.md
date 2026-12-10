# DiskDoctor — Product Requirements Document (PRD)

| Campo | Valor |
|---|---|
| Versão | 0.1 (rascunho para aprovação) |
| Data | 2026-12-10 |
| Tier SDLC | M (app pessoal, várias features, persistência local) |
| Plataforma | Windows 11 (x64) |

## 1. Problema

A unidade C: enche progressivamente sem que o utilizador saiba **o quê**, **quando** e **porquê**. A análise manual mostrou:

- Caches de desenvolvimento em crescimento (uv ≈ 24 GB, pip ≈ 9 GB, npm ≈ 3 GB, HuggingFace, torch).
- Lixo em `%TEMP%` (instaladores) e crash dumps (`C:\ProgramData\Microsoft\WDF\*.hdmp`, `%LOCALAPPDATA%\CrashDumps`).
- Arquivos `.7z`/`.rar` em Downloads já extraídos.
- Ficheiros grandes que não encolhem sozinhos (`.vhdx`, `.ost`, `pagefile.sys`, perfis antigos).
- Limpezas que falham por bloqueios (`uv cache clean` com `uvx blender-mcp` / `uv run` ativos), cuja causa teve de ser procurada à mão.

**Facto relevante para o design (confirmado na documentação do uv):** no Windows, o `link-mode` por defeito do uv é `hardlink`. Ficheiros da cache do uv podem estar ligados por hardlink a venvs, pelo que apagá-los **não liberta** esse espaço. O cálculo de espaço recuperável tem de o refletir.

## 2. Persona

**Paulo — programador e utilizador avançado (único utilizador).**
- Usa Python (uv, pip), Node (npm), ML (HuggingFace, torch), VMs, Outlook.
- Sabe o que é uma cache, mas não quer investigar à mão de cada vez.
- Prioridades: **segurança** (não partir nada), **transparência** (ver antes de apagar) e **repetibilidade**.

## 3. Objetivos e métricas de sucesso

| # | Objetivo | Métrica |
|---|---|---|
| O1 | Diagnosticar rapidamente | Análise de 500 GB em < 5 min (ver ADR-0003) |
| O2 | Explicar o crescimento | Comparação entre 2 snapshots identifica as top 20 pastas por delta |
| O3 | Limpar com segurança | 0 ficheiros apagados fora da seleção confirmada; 0 caminhos da deny-list tocados (garantido por testes) |
| O4 | Diagnosticar bloqueios | Para cada limpeza bloqueada, mostrar PID + command line do processo responsável |
| O5 | Repetível | Análise semanal agendada sem intervenção |

## 4. User stories e critérios de aceitação

Notação: **US-x.y**. Os critérios marcados **[CRÍTICO]** são os quatro critérios críticos do pedido original e cada um tem de ter um teste automático.

### Épico 1 — Visão geral dos discos

**US-1.1** Como Paulo, quero ver o espaço usado e livre de todas as unidades, para saber onde está o problema.
- *Given* várias unidades fixas montadas, *When* abro a app, *Then* vejo para cada uma: letra, rótulo, sistema de ficheiros, total, usado, livre e % livre.
- *Given* uma unidade com menos de 10% livre, *When* a visão geral é mostrada, *Then* a unidade tem um alerta visual e textual ("Pouco espaço"), não dependente só da cor.
- *Given* uma unidade não pronta (leitor vazio, rede desligada), *When* a visão geral é mostrada, *Then* aparece como "Indisponível" sem erro fatal.

### Épico 2 — Análise de pastas

**US-2.1** Como Paulo, quero uma árvore de tamanhos navegável, ordenada por tamanho, com o top N por nível, para encontrar onde está o espaço.
- *Given* uma raiz analisada, *When* expando um nó, *Then* vejo os N filhos maiores (N configurável, por defeito 50) ordenados por tamanho decrescente e um agregado "outros (k itens)".
- *Given* um nó, *Then* vejo o tamanho aparente, o tamanho recuperável real, o número de ficheiros e a data da última modificação.

**US-2.2 [CRÍTICO]** Ignorar reparse points.
- *Given* um junction dentro de uma pasta que aponta para a pasta pai, *When* analiso, *Then* a análise termina e nenhum ficheiro é contado em duplicado (o total é igual ao total sem o junction).
- *Given* um symlink de ficheiro ou de diretório, *When* analiso, *Then* não o sigo e o tamanho do alvo não é somado ao do link.

**US-2.3** Ignorar ficheiros do OneDrive que só existem na cloud.
- *Given* um ficheiro com o atributo `FILE_ATTRIBUTE_OFFLINE` (0x1000) ou `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` (0x400000), *When* analiso, *Then* o ficheiro não conta para o tamanho e a análise **não** provoca o download (não abro o ficheiro).
- *Then* o nó mostra quantos ficheiros só na cloud foram ignorados.

**US-2.4 [CRÍTICO]** Hardlinks.
- *Given* um ficheiro com número de links > 1, *When* calculo o espaço recuperável de uma pasta, *Then* esse ficheiro **não** conta como libertável (recuperável = 0 para esse ficheiro).
- *Given* o mesmo ficheiro físico (mesmo volume + File ID) visto por dois caminhos dentro da análise, *Then* o tamanho aparente total conta-o uma única vez.

**US-2.5** Execução em segundo plano.
- *Given* uma análise em curso, *Then* a interface continua a responder (navegação, cancelar) e vejo o progresso: ficheiros e bytes processados e o caminho atual.
- *Given* uma análise em curso, *When* carrego em Cancelar, *Then* a análise pára em < 2 s e os resultados parciais são marcados como "incompletos" e não são gravados como snapshot.
- *Given* uma pasta sem permissão de leitura, *Then* é contada em "Acesso negado (n)" e a análise continua.

### Épico 3 — Ficheiros grandes

**US-3.1** Como Paulo, quero ver os 50 maiores ficheiros acima de 1 GB, com data de modificação, para decidir o que fazer.
- *Given* uma análise concluída, *When* abro "Ficheiros grandes", *Then* vejo até 50 ficheiros com mais de 1 GiB, ordenados por tamanho, com caminho, tamanho, data de modificação, categoria (se alguma regra corresponder) e classificação.
- *Given* um ficheiro `PROTECTED` (ex.: `pagefile.sys`), *Then* aparece na lista com o rótulo "Protegido" e sem ação de limpeza.

### Épico 4 — Crescimento ao longo do tempo (central)

**US-4.1** Snapshots.
- *Given* uma análise concluída sem cancelamento, *Then* é gravado um snapshot em SQLite local com: data/hora, raiz, totais por pasta até à profundidade configurada (por defeito 6), os ficheiros acima de 100 MB e o espaço livre de cada unidade.

**US-4.2** Comparação.
- *Given* dois snapshots da mesma raiz, *When* os comparo, *Then* vejo as top 20 pastas por delta absoluto (positivo e negativo) e os ficheiros novos com mais de 100 MB.
- *Given* uma pasta que só existe num dos snapshots, *Then* aparece como "Nova" ou "Removida".

**US-4.3** Gráfico.
- *Given* ≥ 2 snapshots, *Then* vejo um gráfico da evolução do espaço livre por unidade, com os valores também disponíveis numa tabela (acessibilidade).

**US-4.4** Agendamento.
- *Given* que ativo a "Análise semanal", *Then* é criada uma tarefa no Task Scheduler, no contexto do utilizador e **sem admin**, que corre a app em modo headless (`--scan --headless`) e grava um snapshot.
- *Given* que desativo a opção, *Then* a tarefa é removida.

### Épico 5 — Detetor de categorias (regras declarativas)

**US-5.1** Regras versionadas.
- *Given* o ficheiro de regras `rules/rules.v1.json` (versionado e validado por JSON Schema), *When* a app arranca, *Then* as regras são carregadas; uma regra inválida é rejeitada com mensagem clara e **não** carrega parcialmente.
- Cada regra tem: `id`, `name`, `paths`/`patterns` (com variáveis de ambiente), `classification` (`SAFE` | `REVIEW` | `PROTECTED`), `explanation` (PT-PT), `regeneration`, `cleanup` (método).

**US-5.2** Regras iniciais (detalhe em `architecture.md` §6):
- **SAFE**: uv, pip, npm, HuggingFace, torch, NuGet e cargo; `%TEMP%`; crash dumps; caches de instaladores do NVIDIA App (caminho a confirmar, ver §9).
- **REVIEW**: Downloads com mais de 90 dias; arquivos já extraídos ao lado; `.ost`; system images do Android SDK; perfis em `C:\Users` sem login recente.
- **PROTECTED**: `C:\Windows`, Program Files, `pagefile.sys`, `hiberfil.sys`, `WinSxS`, `*.vhdx`, `**\vm_bundles\**`.

**US-5.3** Arquivo já extraído.
- *Given* `X.7z` (ou `.zip`/`.rar`) e uma pasta irmã `X\` em que cada entrada listada no arquivo existe com o mesmo caminho relativo e o mesmo tamanho, *Then* o arquivo é marcado "Já extraído — REVIEW".
- *Given* que falta uma entrada ou um tamanho difere, *Then* não é marcado.
- Limitação: a listagem de `.7z`/`.rar` depende de uma biblioteca (ver ADR-0001 e §9).

### Épico 6 — Limpeza segura

**US-6.1** Dry-run obrigatório.
- *Given* que seleciono categorias, *When* peço "Pré-visualizar", *Then* vejo a lista exata de itens (ou o comando oficial a executar), o tamanho aparente, o recuperável real e a classificação de cada item, e o total a libertar.
- Nenhuma ação destrutiva é possível sem passar pelo dry-run.

**US-6.2** Confirmação por categoria.
- *Given* um plano com 3 categorias, *Then* tenho de confirmar cada categoria individualmente; não há "confirmar tudo".
- Itens `PROTECTED` nunca aparecem como selecionáveis.

**US-6.3** Ferramenta oficial primeiro.
- *Given* uma regra com `cleanup.method = "command"` e a ferramenta encontrada no PATH, *Then* a app executa o comando oficial (ex.: `uv cache clean`, `pip cache purge`, `npm cache clean --force`), sem shell, com argumentos fixos definidos na regra, e mostra o stdout/stderr.
- *Given* que a ferramenta não está instalada, *Then* a app oferece o fallback `recycle` dessa regra (se existir), com novo dry-run.
- Nota: o `--force` do `npm cache clean` é uma flag obrigatória do próprio comando e não contorna bloqueios. Opções que contornam locks (ex.: `uv cache clean --force`, que segundo a documentação do uv "pode corromper a cache") **são proibidas**.

**US-6.4** Reciclagem por defeito.
- *Given* uma limpeza de ficheiros, *Then* os ficheiros vão para a Reciclagem.
- *Given* que escolho "Eliminar permanentemente", *Then* aparece uma segunda confirmação explícita que mostra o total.
- *Given* um item que não cabe na Reciclagem, *Then* **não** é eliminado permanentemente em silêncio: a shell avisa (`FOF_WANTNUKEWARNING`) e, se eu cancelar, o item fica como "não reciclável" no log. O comportamento exato vai ser verificado no spike S3 (ADR-0005).

**US-6.5 [CRÍTICO]** Deny-list.
- *Given* um caminho na deny-list fixa (compilada, não configurável), *When* uma regra ou uma escolha manual o incluir (diretamente, por um pai, ou através de um reparse point que lá vá parar), *Then* a limpeza desse item é recusada, nada é apagado e fica uma entrada `denied` no log JSON.

**US-6.6** Log de ações.
- *Given* qualquer ação de limpeza (incluindo recusas e falhas), *Then* é gravada uma linha JSON com timestamp UTC, id da regra, caminho, método, bytes estimados, bytes libertados, resultado e código de erro. **Nunca** com o conteúdo dos ficheiros.

### Épico 7 — Deteção de bloqueios

**US-7.1 [CRÍTICO]** Processos a usar a pasta.
- *Given* um processo com um ficheiro da pasta-alvo aberto, *When* peço para limpar, *Then* vejo o PID, o nome, a command line e o processo pai (se for possível obtê-lo) e **nada é apagado** dessa categoria.
- *Given* um processo cujo executável ou command line referencia a pasta-alvo (ex.: `uvx blender-mcp`), *Then* também é listado, com o motivo "referência na command line".

**US-7.2** Nunca forçar.
- *Given* um bloqueio, *Then* as opções são: "Tentar novamente", "Terminar este processo" (por processo, com confirmação individual que mostra PID e nome) e "Ignorar categoria". A app nunca usa `--force` nem termina processos por iniciativa própria.

### Épico 8 — Itens de sistema (admin a pedido)

**US-8.1** Elevação a pedido.
- *Given* que carrego em "Analisar itens de sistema (requer admin)", *Then* é pedida a elevação UAC só para um processo auxiliar que executa **apenas** `vssadmin list shadowstorage` e `DISM /Online /Cleanup-Image /AnalyzeComponentStore` e devolve os resultados. A app principal continua sem admin.
- *Given* que recuso o UAC, *Then* a secção mostra "Não analisado (elevação recusada)".

**US-8.2** Sugestões (sem aplicar).
- *Then* vejo sugestões em texto, por exemplo: mover o `pagefile.sys` para outra unidade, reduzir o período de email offline do Outlook (que afeta o `.ost`), compactar `.vhdx` (com instruções) ou desativar a hibernação. A app **não** aplica nenhuma.

### Épico 9 — Relatório

**US-9.1** Exportar.
- *Given* um snapshot (e opcionalmente outro para comparar), *When* exporto, *Then* obtenho um `.html` autocontido (sem recursos externos) e um `.txt` com: estado dos discos, top pastas, ficheiros grandes, crescimento, categorias detetadas e recomendações.
- O HTML escapa todos os caminhos (nomes de ficheiros podem conter `<`, `&`, etc.).

### Épico 10 — UI/UX profissional e anti-acidente (acrescentado em 2026-12-10)

Especificação: [`ui-design.md`](ui-design.md).

**US-10.1** Gráficos do conteúdo dos discos.
- *Given* uma análise concluída, *When* abro "Discos", *Then* vejo um donut de composição (por grupo + livre) e um mapa de ocupação em blocos (40 × 12), em que cada bloco representa 1/480 do volume e a soma dos blocos por grupo difere no máximo 1 bloco da proporção exata.
- *Given* "Análise", *Then* vejo um treemap squarified do nó atual, em que a área de cada retângulo é proporcional ao tamanho (erro ≤ 1%), e clicar desce um nível.
- *Then* cada gráfico tem uma alternativa em tabela e um nome de UI Automation.

**US-10.2** Sugestões fundamentadas antes de apagar.
- *Given* uma análise concluída, *Then* vejo as sugestões ordenadas por espaço recuperável real, cada uma com: o que é, porquê, como volta a ser gerado, método e avisos (hardlinks, recente, ferramenta em falta, admin, item > 10 GB).

**US-10.3** Não é possível apagar sem querer.
- *Given* o ecrã de limpeza, *Then* nenhuma categoria vem pré-selecionada.
- *Given* uma categoria REVER no passo "Rever", *Then* todos os itens vêm desmarcados e os itens modificados há menos de 7 dias ficam excluídos.
- *Given* o passo "Confirmar", *Then* o botão de executar só fica ativo 3 s depois de eu marcar "Revi a lista", nunca é o botão por defeito, e `Esc` cancela.
- *Given* "Eliminar permanentemente", *Then* tenho de escrever `ELIMINAR` para ativar o botão.

## 5. Requisitos não funcionais

| ID | Requisito | Verificação |
|---|---|---|
| NFR-1 | Corre **sem admin** por defeito (manifest `asInvoker`) | Teste de manifest + teste manual |
| NFR-2 | Análise de 500 GB em < 5 min em SSD NVMe, ou desvio justificado (ADR-0003) | Benchmark documentado |
| NFR-3 | **Sem rede e sem telemetria**: nenhuma chamada de rede; nenhum pacote de telemetria | Revisão de dependências + teste de arquitetura (sem referências a `System.Net.Http` no código da app) |
| NFR-4 | Logs sem o conteúdo dos ficheiros; caminhos permitidos | Code review + teste |
| NFR-5 | UI em PT-PT; código, identificadores e comentários em inglês | Review |
| NFR-6 | Acessibilidade: tudo operável por teclado, foco visível, contraste ≥ 4.5:1 (WCAG 2.1 AA), nada comunicado só por cor, nomes de UI Automation nos controlos | Checklist + Accessibility Insights (manual) |
| NFR-7 | Distribuição como **um único executável** | Build de CI produz 1 `.exe` |
| NFR-8 | Segurança: nenhuma ação destrutiva sem confirmação; deny-list imune à configuração | Testes dos critérios críticos |
| NFR-9 | Robustez: caminhos longos (> 260), Unicode, acesso negado e ficheiros que desaparecem durante a análise não interrompem a análise | Testes de integração |
| NFR-10 | Dados locais em `%LOCALAPPDATA%\DiskDoctor\` (BD, logs, configuração) | Teste |

## 6. Fora de âmbito (MVP)

- Leitura direta da MFT ou do USN Journal (ao estilo do WizTree).
- Desfragmentação.
- Qualquer limpeza automática sem confirmação (incluindo na análise agendada, que **só** analisa).
- Limpeza do registo do Windows.
- Aplicar sugestões de sistema (pagefile, Outlook, hibernação, compactar VHDX).
- Limpar dentro do WinSxS ou dos pontos de restauro (só medir).
- Unidades de rede e sistemas de ficheiros não NTFS (contam na visão geral, mas não são suportados na análise profunda).
- Multiutilizador, sincronização e cloud.
- Instalador MSI/MSIX e auto-update.

## 7. Priorização MoSCoW

| Prioridade | Itens |
|---|---|
| **Must** (MVP) | US-1.1, US-2.1–2.5, US-3.1, US-4.1, US-4.2, US-5.1, US-5.2 (SAFE + PROTECTED + REVIEW de Downloads/.ost/Android), US-6.1–6.6, US-7.1, US-7.2, US-10.1–10.3, NFR-1…10 |
| **Should** | US-4.3 (gráfico), US-4.4 (agendamento), US-9.1 (relatório), US-5.3 (arquivos extraídos), regra de perfis antigos |
| **Could** | US-8.1/8.2 (itens de sistema), tamanho alocado em disco (compressão/sparse) para além do tamanho lógico, tema escuro |
| **Won't (agora)** | Tudo o que está em §6 |

### MVP

> **Analisar → ver a árvore e os ficheiros grandes → gravar e comparar snapshots → detetar categorias por regras → dry-run → limpar com confirmação (comando oficial ou Reciclagem) com deny-list, deteção de bloqueios e log JSON.**

Release 1.0 = MVP + todos os itens Should.

## 8. Pressupostos

- A1: Windows 11 x64; volumes NTFS para a análise profunda.
- A2: As ferramentas `uv`, `pip`, `npm`, `hf` e `dotnet` podem não estar no PATH; quando existem, a localização da cache é obtida da própria ferramenta (`uv cache dir`, `pip cache dir`, `npm config get cache`), com fallback para o caminho por defeito documentado.
- A3: "Perfil sem login recente" = perfil em `C:\Users` cuja `LastWriteTime` de `NTUSER.DAT` tem mais de 180 dias (heurística; é REVIEW, nunca SAFE). O perfil atual e os perfis especiais (Default, Public, All Users) são excluídos.
- A4: Crash dumps em `C:\ProgramData\Microsoft\WDF` podem exigir admin para apagar; sem admin, o item é reportado como "requer admin" e não é tentado.
- A5: A Reciclagem é por volume e tem quota; itens maiores do que a quota não podem ser reciclados (ver US-6.4).

## 9. Questões em aberto (a resolver antes ou durante a Fase 3)

| # | Questão | Proposta |
|---|---|---|
| Q1 | Caminho exato das caches de instaladores do NVIDIA App na tua máquina | Indica-me o caminho (ou corro um spike quando tiver acesso ao Windows); até lá a regra fica desativada |
| Q2 | Listar conteúdo de `.7z`/`.rar` exige uma biblioteca de terceiros (o .NET só lê `.zip` nativamente) | Ver ADR-0001: MVP com `.zip` nativo; `.7z`/`.rar` via `7z.exe l` se o 7-Zip estiver instalado (sem dependência embutida) |
| Q3 | "Apps" com `vm_bundles` | Regra por padrão `**\vm_bundles\**` → PROTECTED. Confirma se há outras pastas a proteger |

## 10. Riscos

| Risco | Impacto | Mitigação |
|---|---|---|
| Apagar algo errado | Crítico | Deny-list compilada, dry-run, Reciclagem por defeito, confirmação por categoria, testes dos critérios críticos |
| Espaço "libertado" inferior ao esperado (hardlinks do uv) | Médio | Mostrar recuperável real ≠ aparente; explicar na regra do uv |
| Performance da contagem de hardlinks | Médio | ADR-0003: `GetFileInformationByName` (Win11 24H2+) com fallback |
| Deteção de bloqueios incompleta (o Restart Manager trabalha por ficheiro) | Médio | Estratégia em duas camadas (ADR-0004) + a própria ferramenta oficial falha em segurança |
| O processo elevado ser usado como vetor | Alto | Helper com comandos fixos, sem argumentos do utilizador, e named pipe com ACL (ver threat model) |
| Não é possível executar a app neste ambiente de desenvolvimento (Linux) | Médio | Domínio multiplataforma testado aqui; o código Windows é testado no CI `windows-latest`; testes manuais pelo utilizador |
