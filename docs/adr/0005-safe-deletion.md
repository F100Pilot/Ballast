# ADR-0005 — Pipeline de eliminação segura

- Estado: **Aceite** (2026-12-10) (validar a Reciclagem com o spike S3)

## Decisão
Pipeline por item, com ordem fixa e testada:
1. **Canonicalizar**: `Path.GetFullPath` → abrir um handle com `FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS` → `GetFinalPathNameByHandleW` → normalizar (sem `\\?\`, nomes longos em vez de 8.3, sem distinguir maiúsculas).
2. **Deny-list** (compilada, `Subtree`/`Node`; ver `architecture.md` §7) aplicada ao caminho pedido **e** ao canónico. Se for recusado: log `denied` e o item é ignorado. Nenhuma regra, configuração ou escolha manual consegue ultrapassá-la.
3. **Classificação**: um item `PROTECTED` por regra também é recusado (segunda barreira).
4. **Reparse points**: um item que seja um reparse point *name surrogate* é excluído (log `skipped`), para nunca atuar sobre um alvo de link.
5. **Bloqueios**: ADR-0004. Se houver processos, log `blocked` e a categoria inteira é ignorada.
6. **Revalidação** (passos 1–4) imediatamente antes da operação (mitigação de TOCTOU).
7. **Executar**:
   - `recycle` (defeito): `SHFileOperationW(FO_DELETE)` com `FOF_ALLOWUNDO | FOF_WANTNUKEWARNING | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI`, um item por chamada (para obter o resultado por item). Segundo a documentação da shell, `FOF_WANTNUKEWARNING` faz aparecer um aviso quando um item seria eliminado em vez de reciclado, mesmo com `FOF_NOCONFIRMATION`. **Spike S3** confirma o comportamento real com um item maior do que a quota.
     - *Alteração face à proposta inicial* (`IFileOperation`): o `SHFileOperationW` tem flags e semântica equivalentes para este caso, é uma única chamada Win32 sem COM, e é mais simples de auditar e de testar. A Microsoft recomenda o `IFileOperation` para cenários novos com UI de progresso própria da shell, que não usamos. Reavaliar se o spike S3 revelar diferenças.
   - `permanent`: só depois de uma segunda confirmação na UI; `DeleteFileW`/`RemoveDirectoryW` bottom-up, sem seguir reparse points.
   - `command`: ADR-0002.
8. **Log** (JSONL): uma linha por item com o resultado e os bytes. Os bytes libertados são medidos pelo espaço livre do volume antes e depois, para os comandos, e pela soma dos tamanhos recuperáveis, para a Reciclagem.

## Consequências
- ✅ O critério crítico "deny-list → recusa + log" é garantido pelo passo 2, que é puro e testável em unitários; a canonicalização é testada em integração (junction → pasta protegida, nome 8.3).
- ⚠️ Os bytes reciclados continuam a ocupar disco até a Reciclagem ser esvaziada. A UI diz isto explicitamente.
