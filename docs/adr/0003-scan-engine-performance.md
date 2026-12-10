# ADR-0003 — Motor de análise e meta de performance

- Estado: **Aceite** (2026-12-10) (a meta numérica fica pendente do spike S1)

## Contexto
Requisitos: 500 GB em < 5 min; não contar nada em duplicado; não entrar em ciclos; ignorar ficheiros só na cloud sem os descarregar; hardlinks (recuperável ≠ aparente); progresso e cancelamento. A leitura da MFT está fora do âmbito.

## Decisões

### 1. Enumeração
`FindFirstFileExW(FindExInfoBasic, FIND_FIRST_EX_LARGE_FETCH)` via CsWin32, com caminhos `\\?\` (caminhos longos). Devolve atributos, tamanho, datas e, para reparse points, a **reparse tag** (`dwReserved0`). É por isso que se usa em vez de `System.IO.Enumeration`, que não expõe a tag.

### 2. Reparse points (refinamento do requisito)
O requisito diz "ignorar junctions/symlinks (ReparsePoint)". Ignorar **todos** os reparse points excluiria o OneDrive, porque as pastas e os ficheiros sincronizados localmente também são reparse points (tags de cloud). Por isso:
- **Não descer nem contar** entradas cuja tag seja *name surrogate* (`IsReparseTagNameSurrogate`: bit `0x20000000`), o que inclui junctions/mount points (`0xA0000003`), symlinks (`0xA000000C`) e symlinks WSL.
- Outras tags (cloud, dedup, etc.) são tratadas como entradas normais, sujeitas à regra de cloud-only abaixo.
- Defesa em profundidade: limite de profundidade (1024). Sem seguir reparse points, a árvore NTFS é acíclica (não existem hardlinks de diretórios).

### 3. Cloud-only
Um ficheiro com `FILE_ATTRIBUTE_OFFLINE` (0x1000) ou `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` (0x400000) ([constantes](https://learn.microsoft.com/en-us/windows/win32/fileio/file-attribute-constants)) não é aberto nem contado, só contabilizado em "ignorados (cloud)". A decisão é tomada só com os dados da enumeração, sem abrir o ficheiro.

### 4. Hardlinks
- Windows 11 24H2+: `GetFileInformationByName(path, FileStatBasicByNameInfo)` devolve `NumberOfLinks`, `FileId` e `VolumeSerialNumber` sem abrir um handle ([FILE_STAT_BASIC_INFORMATION](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntifs/ns-ntifs-file_stat_basic_information), mínimo Windows 11 24H2).
- Fallback (versões anteriores ou `ERROR_NOT_SUPPORTED`): `CreateFileW(FILE_READ_ATTRIBUTES, share all, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT)` + `GetFileInformationByHandle`.
- Regras: aparente = soma com dedupe por (volume, FileId) quando links > 1; recuperável = soma só quando links == 1.
- Nota: no Windows o uv usa `link-mode = hardlink` por defeito ([uv settings](https://docs.astral.sh/uv/reference/settings/)), o que torna este cálculo relevante para a maior cache do utilizador.

### 5. Concorrência e memória
- Uma fila de diretórios consumida por `Environment.ProcessorCount` workers (`System.Threading.Channels`).
- Cada nó guarda: totais (aparente, recuperável, nº de ficheiros, nº de cloud-only, nº de acessos negados), os filhos-diretório e um **heap limitado com o top N de ficheiros**. Os restantes ficheiros contam só no agregado, pelo que a memória é O(diretórios + N × diretórios), não O(ficheiros).
- Progresso: contadores atómicos lidos pela UI a cada 250 ms (sem inundar o dispatcher).
- Cancelamento: `CancellationToken` verificado em cada diretório e a cada 1000 ficheiros.

### 6. Eficiência (2026-12-10)
- **Memória**: cada ficheiro guardado (top N por pasta ou ficheiro grande) guarda só o **nome** e uma referência ao caminho da pasta, que é partilhado e não copiado. Só ficam em memória os ficheiros que entram no top N ou que são grandes. O top N por pasta baixou de 50 para **20** (o que a UI mostra).
  - Memória: O(pastas × 20), não O(ficheiros). O teste com 100 000 ficheiros confirma o limite e os totais exatos.
- **Paralelismo** limitado a 2–8 workers: acima disso um SSD quase não ganha e o sistema fica menos fluido.
- **Regras**: o glob rejeita primeiro pelo prefixo literal, sem alocações, porque é chamado para cada pasta × cada regra.
- **Análise agendada**: corre em *background processing mode* do Windows (`PROCESS_MODE_BACKGROUND_BEGIN`), com prioridade baixa de CPU, I/O e memória.

## Meta de performance
- Meta: **500 GB em < 5 min**, com a cache do sistema de ficheiros fria, num SSD NVMe, em Windows 11 24H2+.
- **Não é possível verificar esta meta no ambiente atual** (Linux). O spike S1, num Windows real, mede: (a) só a enumeração; (b) a enumeração + o número de links. Resultados e hardware são registados aqui.
- Se a meta falhar por causa da consulta do número de links (provável no caminho de fallback, porque abre um handle por ficheiro), as opções, por ordem, são:
  1. aumentar o paralelismo de I/O;
  2. consultar o número de links por diretório em lotes;
  3. aceitar o desvio e documentá-lo aqui.

  **Não** se relaxa o critério crítico dos hardlinks para ganhar velocidade.

## Consequências
- ✅ Correto para junctions, symlinks, OneDrive e hardlinks.
- ⚠️ Mede o tamanho lógico, não o espaço alocado (compressão NTFS, ficheiros sparse). O tamanho alocado fica como "Could".
