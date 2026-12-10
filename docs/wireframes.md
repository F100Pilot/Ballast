# DiskDoctor — Wireframes (baixa fidelidade)

Convenções: `[Botão]`, `( ) opção`, `[x] checkbox`, `▸/▾` nó da árvore e `⚠` alerta (sempre acompanhado de texto, nunca só cor). A navegação lateral é igual em todos os ecrãs; `Ctrl+1..7` muda de secção.

## W1 — Discos (ecrã inicial)

```
┌──────────────┬───────────────────────────────────────────────────────────────┐
│ DiskDoctor   │  Discos                                         [Atualizar F5]│
│              │                                                               │
│ ▸ Discos     │  Unidade  Rótulo   FS    Total    Usado    Livre     % livre  │
│   Análise    │  ──────────────────────────────────────────────────────────── │
│   Ficheiros  │  C:       Windows  NTFS  953 GB   901 GB   52 GB    5% ⚠ Pouco│
│   grandes    │           ████████████████████████████████████████████░░     │
│   Crescimento│  D:       Dados    NTFS  1.8 TB   0.9 TB   0.9 TB  50%        │
│   Limpeza    │           ██████████████████████░░░░░░░░░░░░░░░░░░░░░░░     │
│   Sistema    │  E:       —        —     —        —        —     Indisponível │
│   Relatórios │                                                               │
│              │  Última análise de C: há 6 dias · livre: −4.2 GB desde então  │
│              │  [Analisar C:]   [Ver crescimento]                            │
└──────────────┴───────────────────────────────────────────────────────────────┘
```

## W2 — Análise (árvore)

```
┌──────────────┬───────────────────────────────────────────────────────────────┐
│ …            │  Análise  Raiz: [C:\            ▾] [Analisar]  [Cancelar Esc] │
│              │  ▓▓▓▓▓▓▓▓▓▓▓░░░░░░  1 204 331 ficheiros · 412 GB · 02:13      │
│              │  A ler: C:\Users\paulo\AppData\Local\uv\cache\wheels-v5\…     │
│              │                                                               │
│              │  Nome                        Aparente  Recuperável Ficheiros Cat.│
│              │  ▾ C:\                        901 GB    —           2.1 M        │
│              │    ▾ Users                    512 GB    430 GB      1.4 M        │
│              │      ▾ paulo                  498 GB    418 GB      1.3 M        │
│              │        ▾ AppData\Local        140 GB    121 GB      900 k        │
│              │          ▸ uv\cache           24.1 GB   11.3 GB ⓘ   310 k   SAFE │
│              │          ▸ pip\Cache           9.0 GB    9.0 GB      41 k   SAFE │
│              │          ▸ npm-cache           3.1 GB    3.1 GB     120 k   SAFE │
│              │          · outros (214 itens) 12.0 GB   …                        │
│              │    ▸ Windows                  38 GB     —           …   PROTEG. │
│              │                                                               │
│              │  ⓘ 12.8 GB do uv estão ligados por hardlink a venvs e não      │
│              │    seriam libertados.                                         │
│              │  Ignorados: 3 412 só na cloud (OneDrive) · 57 acesso negado   │
│              │  Top N por nível: [50 ▾]                                      │
└──────────────┴───────────────────────────────────────────────────────────────┘
```

## W3 — Crescimento

```
┌──────────────┬───────────────────────────────────────────────────────────────┐
│ …            │  Crescimento   Comparar [03-12-2026 ▾] com [10-12-2026 ▾]     │
│              │                                                               │
│              │  Espaço livre em C:                     [Ver como tabela]     │
│              │  80 GB ┤●                                                    │
│              │  60 GB ┤   ●──●                                              │
│              │  40 GB ┤         ●──●──●                                     │
│              │        └──┬────┬────┬────┬────┬──                            │
│              │          out   nov       dez                                  │
│              │                                                               │
│              │  Pastas com mais crescimento        Δ           Estado        │
│              │  …\AppData\Local\uv\cache          +3.4 GB                    │
│              │  …\.cache\huggingface\hub          +2.1 GB                    │
│              │  …\Downloads                       +1.0 GB                    │
│              │  …\AppData\Local\Temp              −0.6 GB                    │
│              │  …\Projects\new-model              +0.9 GB      Nova          │
│              │                                                               │
│              │  Ficheiros novos > 100 MB                                     │
│              │  model-q4.gguf   4.1 GB   …\huggingface\hub\…   08-12-2026   │
└──────────────┴───────────────────────────────────────────────────────────────┘
```

## W4 — Limpeza: seleção + dry-run

```
┌──────────────┬───────────────────────────────────────────────────────────────┐
│ …            │  Limpeza                                                      │
│              │                                                               │
│              │  SEGURO (regenerável)                                         │
│              │  [x] Cache do uv          24.1 GB (recuperável 11.3 GB) ⓘ     │
│              │       Método: comando oficial  uv cache clean                 │
│              │       C:\Users\paulo\.local\bin\uv.exe                        │
│              │  [x] Cache do pip          9.0 GB   Método: pip cache purge   │
│              │  [ ] %TEMP% (> 24 h)       2.3 GB   Método: Reciclagem        │
│              │  REVER (decides tu)                                           │
│              │  [ ] Downloads > 90 dias   6.2 GB   (87 ficheiros) [Ver lista]│
│              │  [ ] Arquivos já extraídos 3.0 GB   (4 ficheiros)  [Ver lista]│
│              │  PROTEGIDO — não é possível selecionar                        │
│              │      pagefile.sys 16 GB · WinSxS · *.vhdx 40 GB  [Porquê?]     │
│              │                                                               │
│              │  [Pré-visualizar (dry-run)]                                   │
│              │  ───────────────────────────────────────────────────────────  │
│              │  Dry-run: 2 categorias · estimativa a libertar: 20.3 GB       │
│              │  ( ) Reciclagem (defeito)  ( ) Eliminar permanentemente       │
│              │  Cada categoria pede confirmação própria.                     │
│              │  [Confirmar "Cache do uv"…]  [Confirmar "Cache do pip"…]      │
└──────────────┴───────────────────────────────────────────────────────────────┘
```

## W5 — Diálogo de bloqueio

```
┌──────────────────────────────────────────────────────────────────┐
│ ⚠ Cache do uv está em uso — nada foi apagado                      │
│                                                                  │
│ PID    Processo     Command line                      Lançado por │
│ 18244  uvx.exe      uvx blender-mcp                   claude.exe  │
│ 18260  python.exe   …\uv\cache\archive-v0\…\python.exe -m …  uvx.exe │
│ 9120   uv.exe       uv run train.py                   pwsh.exe    │
│                                                                  │
│ Motivo: ficheiro aberto (Restart Manager) · referência na        │
│ command line                                                     │
│                                                                  │
│ [Tentar novamente]  [Terminar processo selecionado…]  [Ignorar]  │
└──────────────────────────────────────────────────────────────────┘
```
"Terminar processo selecionado…" abre uma segunda confirmação, só para esse processo, com o PID, o caminho completo e a command line.

## W6 — Sistema (admin a pedido)

```
┌──────────────┬───────────────────────────────────────────────────────────────┐
│ …            │  Itens de sistema                                             │
│              │  [🛡 Analisar itens de sistema (requer admin)]                 │
│              │  Pontos de restauro (vssadmin): Não analisado                 │
│              │  WinSxS (DISM):                 Não analisado                 │
│              │                                                               │
│              │  Sugestões (a app não as aplica)                              │
│              │  • pagefile.sys (16 GB) em C:. Podes movê-lo para D: em …     │
│              │  • Outlook .ost (11 GB). Reduz "Manter email offline" para …  │
│              │  • Docker\disk.vhdx (40 GB). Compactar com Optimize-VHD …     │
└──────────────┴───────────────────────────────────────────────────────────────┘
```
