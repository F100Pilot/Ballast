# ADR-0001 — Stack: .NET 10 (LTS) + WPF, publicado como single-file

- Estado: **Aceite** (2026-12-10)
- Data: 2026-12-10

## Contexto
É precisa uma app de desktop para Windows 11 com:
1. Acesso nativo a APIs do Windows: enumeração NTFS com reparse tags, número de links, Restart Manager, Reciclagem (`IFileOperation`, COM), WMI, Task Scheduler e UAC.
2. Análise rápida (500 GB em < 5 min).
3. Distribuição como um único executável.
4. Um único programador, com manutenção a longo prazo e UI acessível em PT-PT.

## Versões verificadas (dezembro de 2026)
| Item | Versão atual | Fonte |
|---|---|---|
| .NET 10 | LTS, lançado em 2025-11-11, suportado até 2028-11-14 | [.NET Support Policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) |
| .NET 11 | STS, lançado em 2026-11-10, suportado até 2028-11-14 | idem |
| Windows App SDK (WinUI 3) | linha 2.x (2.4.0 em 2026-08) | [Release channels](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-channels) |
| PySide6 | 6.12 (Qt 6.12 LTS) | [Qt blog](https://www.qt.io/blog/qt-for-python-release-6.12-is-here) |
| Tauri | 2.12 | [Tauri 2.12](https://v2.tauri.app/blog/tauri-2.12/) |
| Microsoft.Windows.CsWin32 | 0.3.371 | [NuGet](https://www.nuget.org/packages/Microsoft.Windows.CsWin32) |
| Microsoft.Data.Sqlite | 10.0.11 | [NuGet](https://www.nuget.org/packages/Microsoft.Data.Sqlite) |
| xunit.v3 | 4.0.0 (Microsoft Testing Platform v2) | [xUnit](https://xunit.net/releases/v3/4.0.0) |

As versões exatas ficam fixadas no `Directory.Packages.props` e no `global.json` na Fase 4, depois de confirmadas no NuGet nesse momento.

## Opções e avaliação (1–5)
| Critério (peso) | .NET 10 + WPF | .NET 10 + WinUI 3 | Python + PySide6 | Tauri 2 (Rust + WebView2) |
|---|---|---|---|---|
| APIs Windows nativas (35%) | **5**: P/Invoke gerado pelo CsWin32 a partir dos metadados oficiais; COM interop; WMI | **5**: igual | **3**: ctypes/pywin32; COM mais trabalhoso | **4**: crate `windows`; mais código `unsafe` |
| Performance da análise (30%) | **4**: código nativo via JIT/AOT, paralelismo real | **4** | **2**: loop por ficheiro interpretado; o GIL limita o paralelismo | **5** |
| Um único executável (20%) | **4**: `PublishSingleFile` + `SelfContained` + `IncludeNativeLibrariesForSelfExtract`; as libs nativas são extraídas para `%TEMP%\.net` no 1.º arranque ([docs](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)) | **3**: só *unpackaged + self-contained* (WinAppSDK ≥ 1.5); extração para temp; maior ([docs](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/unpackage-winui-app)) | **2**: PyInstaller/Nuitka onefile com Qt; grande; extração para temp | **4**: exe pequeno; depende do WebView2 runtime |
| Produtividade, testes e acessibilidade (15%) | **5**: maduro; UI Automation nativa; testável | **3**: tooling XAML menos maduro | **4**: linguagem que já usas | **2**: duas linguagens + fronteira IPC; a acessibilidade depende do HTML |
| **Total ponderado** | **4,50** | 4,00 | 2,65 | 4,00 |

## Decisão
**.NET 10 LTS + WPF**, com o domínio em `net10.0` (multiplataforma, testável fora do Windows) e os adaptadores em `net10.0-windows`. P/Invoke via **CsWin32** (gera assinaturas a partir dos metadados oficiais do Windows SDK, em vez de as escrever à mão). Publicação `win-x64`, self-contained, single-file.

Porque não o .NET 11: é STS, saiu há 1 mês e tem o mesmo fim de suporte (2028-11-14). O .NET 10 é LTS e o ecossistema é mais estável. Pode-se migrar mais tarde.

## Consequências
- ✅ Acesso de primeira classe a todas as APIs necessárias; uma só linguagem.
- ✅ O domínio é testável em Linux (o ambiente de desenvolvimento atual) e em Windows (CI).
- ⚠️ O WPF só corre em Windows: os testes de UI e de adaptadores só correm no CI `windows-latest`.
- ⚠️ O single-file do WPF precisa de `IncludeNativeLibrariesForSelfExtract=true`. Verificar o exe num Windows limpo (DoD do walking skeleton).
- ⚠️ O tamanho do exe self-contained é de dezenas de MB (aceite). Trimming não é suportado de forma fiável em WPF e não é usado.
- Dependências externas limitadas a pacotes Microsoft: CsWin32, Microsoft.Data.Sqlite e System.Management. Sem framework MVVM nem biblioteca de gráficos: o gráfico é desenhado com primitivas WPF.
