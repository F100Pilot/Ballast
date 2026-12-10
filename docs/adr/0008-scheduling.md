# ADR-0008 — Agendamento semanal via schtasks.exe

- Estado: **Aceite** (2026-12-10) (validar com o spike S4)

## Opções
1. **`schtasks.exe`** (incluído no Windows), com argumentos via `ArgumentList` e sem shell.
2. A API COM do Task Scheduler (`ITaskService`) via CsWin32: mais código para o mesmo resultado.
3. Uma biblioteca de terceiros: uma dependência desnecessária.

## Decisão
Opção 1: `schtasks /Create /TN "DiskDoctor\WeeklyScan" /TR "\"<exe>\" --scan <root> --headless" /SC WEEKLY /D <dia> /ST <hora> /F` no contexto do utilizador atual e sem `/RL HIGHEST` (sem admin). Remoção com `/Delete /TN ... /F`. O `/F` do schtasks só sobrescreve a tarefa da própria app.

O modo headless **só analisa e grava o snapshot**. Nunca limpa.

## Validação (spike S4)
Confirmar que a criação funciona sem admin e que a tarefa corre com a sessão iniciada. Se falhar, mudar para a opção 2.

## Consequências
- ⚠️ Se o exe mudar de localização, a tarefa fica a apontar para um caminho inválido. A app verifica no arranque e oferece-se para recriar a tarefa.
