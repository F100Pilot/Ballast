# ADR-0007 — Elevação a pedido com processo auxiliar

- Estado: **Aceite** (2026-12-10)

## Contexto
`vssadmin list shadowstorage` e `DISM /Online /Cleanup-Image /AnalyzeComponentStore` exigem admin. A app tem de correr sem admin por defeito (NFR-1).

## Opções
1. **O mesmo exe com `--elevated-probe <pipeName>`**, lançado com `ShellExecuteEx` + verbo `runas`; os resultados voltam por named pipe.
2. Um segundo exe dedicado: mais um artefacto a distribuir (vai contra o single-file).
3. Reiniciar a app inteira como admin: contraria o menor privilégio.

## Decisão
Opção 1.
- O processo principal cria um named pipe com um nome aleatório (GUID) e uma ACL que só permite o SID do utilizador atual e o grupo Administradores, e lança o helper.
  - *Adenda (v0.3.0)*: os Administradores foram acrescentados porque, numa conta padrão, o UAC pede credenciais de outra conta de administrador. O helper corre então com outro SID e, sem esta entrada, não conseguiria abrir o pipe. Um administrador já tem controlo total da máquina, por isso não há perda de segurança.
- O helper valida que recebeu **exatamente** um argumento com o formato de um nome de pipe. Executa só os dois comandos, com caminhos absolutos (`%WINDIR%\System32\vssadmin.exe`, `%WINDIR%\System32\Dism.exe`), `UseShellExecute=false` e timeout. Envia stdout, stderr e o exit code em JSON pelo pipe e termina.
- O helper não lê nenhum ficheiro de configuração nem de regras, não escreve em disco e não carrega a UI.
- O processo principal faz o parse do output como texto não confiável (com regex tolerante e o resultado bruto disponível em "Detalhes").

## Consequências
- ✅ A superfície elevada é mínima e auditável.
- ⚠️ O output do DISM/vssadmin é localizado (PT-PT ou EN, conforme o idioma do Windows). O parser tem de suportar os dois idiomas e, quando não reconhece o formato, mostra o texto bruto.
