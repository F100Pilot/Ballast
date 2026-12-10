# ADR-0004 — Deteção de processos que bloqueiam uma pasta

- Estado: **Aceite** (2026-12-10) (validar com o spike S2)

## Contexto
O `uv cache clean` falhou por causa de processos ativos (`uvx blender-mcp`, `uv run`). É preciso mostrar o PID, o nome, a command line e o processo pai **antes** de limpar, e nunca forçar.

Facto: o Restart Manager regista **ficheiros** (além de serviços e processos), e a documentação desaconselha uma chamada por ficheiro: os ficheiros devem ser agrupados ([RmRegisterResources](https://learn.microsoft.com/en-us/windows/win32/api/restartmanager/nf-restartmanager-rmregisterresources)). A documentação não diz que aceita diretórios; assume-se que não.

## Decisão: duas camadas, cujos resultados são unidos
1. **Restart Manager** (`RmStartSession` → `RmRegisterResources` → `RmGetList` → `RmEndSession`) sobre um **conjunto limitado de ficheiros relevantes** da pasta-alvo: executáveis e módulos (`*.exe`, `*.dll`, `*.pyd`), ficheiros de lock (`*.lock`, `.lock`) e ficheiros modificados nos últimos 10 min. O conjunto é limitado (ex.: 5000), registado em lotes numa única sessão.
2. **Correspondência de processos** via WMI `Win32_Process` (`System.Management`): `ExecutablePath` dentro da pasta-alvo, **ou** `CommandLine` que contém a pasta-alvo, **ou** um executável da ferramenta dona da regra (ex.: `uv.exe`/`uvx.exe` para `dev.uv.cache`). O processo pai vem de `ParentProcessId` (nome e command line do pai, se ainda existir).
3. Rede de segurança: o próprio comando oficial falha se a cache estiver bloqueada (o `uv cache clean` espera pelo lock). Um timeout curto (`UV_LOCK_TIMEOUT`, se suportado pela versão instalada; a confirmar no spike) evita esperas infinitas.

## Limitações conhecidas
- Sem admin, o WMI não devolve a `CommandLine` de processos elevados ou de outros utilizadores. Aparece "indisponível (requer admin)".
- A camada 1 não deteta um ficheiro aberto que fique fora do conjunto limitado. A camada 2 e a rede de segurança compensam.
- "Que app lançou o processo" = a cadeia de processos pai (até 3 níveis); se o pai já terminou, mostra-se "desconhecido".

## Terminar processos
Só por ação explícita, **um processo de cada vez**, com uma confirmação que mostra o PID, o nome, o caminho completo do executável e a command line. Usa `Process.Kill(entireProcessTree: false)`. Fica registado no log.

## Consequências
- ✅ Cobre o caso real (`uvx` corre `python.exe` a partir da cache do uv: módulos carregados = ficheiros bloqueados, e a command line referencia a ferramenta).
- ⚠️ Heurístico. O teste crítico usa um processo filho que mantém um ficheiro aberto na pasta-alvo e verifica que o PID e a command line são devolvidos e que nada é apagado.
