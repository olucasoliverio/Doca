# Doca

Dock e barra de menu estilo macOS para Windows 11, em .NET 10 / WPF.

![Doca rodando no Windows 11: Dock, barra de menu e Spotlight](assets/doca.jpg)

## Instalar / atualizar

```powershell
.\install.ps1             # publica em %LOCALAPPDATA%\Programs\Doca, cria atalho no Menu Iniciar e inicia
.\install.ps1 -Startup    # idem + iniciar com o Windows
.\install.ps1 -Uninstall  # remove (preferências ficam em %APPDATA%\Doca)
```

A cópia instalada é separada da pasta do código: dá para compilar e testar sem fechar o Doca em uso.

### Instalador para outro PC

```powershell
.\build-installer.ps1     # gera dist\Doca-Setup-<versão>.exe (precisa do Inno Setup 6: winget install JRSoftware.InnoSetup)
```

O instalador é self-contained (leva o .NET junto, ~50 MB), instala por usuário sem pedir admin na mesma pasta do `install.ps1`, cria o atalho no Iniciar, oferece "Iniciar com o Windows" e aparece em Aplicativos instalados com desinstalador. Antes de atualizar/desinstalar fecha o Doca com `--quit` (que devolve a taskbar). Sem assinatura digital: o SmartScreen avisa na primeira vez ("Mais informações" → "Executar assim mesmo"). A versão vem de `<Version>` no `Doca.csproj`.

## Desenvolver

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Doca.exe --preview   # não mexe na taskbar
```

Linha de comando: `--quit` fecha a instância aberta (restaurando tudo), `--settings` abre as Preferências, `--spotlight` abre o Spotlight, `--welcome` mostra a tela de boas-vindas, `--preview` testa sem esconder a taskbar.

Testes automáticos (configuração, vigia, contas do Spotlight, Jump Lists), sem fechar o Doca em uso:

```powershell
dotnet test tests -c Release -o "$env:TEMP\doca-tests"
```

Antes de publicar uma mudança grande, passe pela [lista de testes](TESTES.md).

## Recursos

- **Dock** (uma por tela): ampliação, esconder automaticamente, badges de notificação, barra de progresso (downloads, cópias), pré-visualização de janelas, arrastar para reordenar/fixar/remover, lixeira. Botão direito como no Mac (janelas, Opções, Ocultar, Encerrar/Forçar com Shift ou Alt) e com a **Jump List** do app (recentes, fixados, tarefas como "Nova janela anônima").
- **Barra de menu** (uma por tela): menus do app em foco, ícones da bandeja (inclusive os escondidos), painéis próprios de calendário, som (volume e saída), Wi-Fi e Bluetooth.
- **Central de Controle**: Wi-Fi, Bluetooth, modo escuro, projetar, brilho de cada monitor (DDC/CI), volume e música.
- **Música tocando** na barra (Spotify, YouTube…) com capa, tempo e controles.
- **Spotlight** (Alt+Espaço ou a lupa da barra): apps, janelas abertas, arquivos (recentes e do índice do Windows), itens copiados (Enter cola no app em uso), páginas de Configurações, contas e busca na web. Comandos: `timer 10`, `timer 1h30`, `volume 30`, `mudo`, `microfone`, o nome de uma saída de som, `pausar`. Antes de digitar, mostra os mais usados e os arquivos recentes.
- Some só na tela que tem um app em tela cheia; cantos arredondados; Alt+` alterna janelas do mesmo app.
- Tudo configurável em **Preferências** (logo da barra → Preferências do Doca…).

## Recuperação automática

O Doca inicia um processo vigia (`Doca.exe --watchdog <pid>`, sem interface). Se o Doca terminar sem passar pela saída normal:

| Como terminou | O vigia |
|---|---|
| Travamento | libera o espaço das barras, restaura a taskbar e reabre o Doca (até 3 vezes em 2 minutos) |
| "Finalizar tarefa" no Gerenciador | libera o espaço e restaura a taskbar, sem reabrir |

Desligar o PC ou sair da sessão não conta como travamento.

Ocorrências ficam em `%APPDATA%\Doca\log.txt`.

As preferências (`config.json`) são gravadas sem nunca deixar o arquivo pela metade, e a gravação anterior fica em `config.json.bak`. Se o arquivo se estragar, o Doca usa a cópia e guarda o estragado em `config.json.danificado`. Para voltar ao padrão de fábrica, feche o Doca e apague `config.json` **e** `config.json.bak`.

## Arquitetura

| Arquivo | Responsabilidade |
|---|---|
| `DockWindow.cs` | Dock: layout, animação (vsync, só quando algo se move), entrada, arrastar |
| `MenuBarWindow.cs` | Barra de menu e itens de status |
| `BarFx.cs` | Destaque animado dos itens da barra, ícones monocromáticos da bandeja, equalizador da música |
| `Island.cs` | Ilha dinâmica: entalhe no topo (relógio, música, avisos de volume, brilho, fones, Caps Lock) e o painel com abas |
| `IslandWidgets.cs` | Aba Início da ilha: música em cima e os outros cartões em pares (só os que têm algo a mostrar), e o monitor de CPU/GPU/memória/rede |
| `Peripherals.cs` | Bateria do mouse Rapoo e do headset MCHOSE V9 PRO (receptores 2.4 GHz, protocolos HID dos fabricantes) |
| `WelcomeWindow.cs` | Tela da primeira abertura: onde fica cada coisa e as quatro escolhas principais |
| `Look.cs` | Regras visuais do Doca inteiro: cor de destaque, vermelho, tamanhos de letra, cantos e o símbolo |
| `Themes.cs` | Temas da ilha (escuros e claros) e a barra de progresso com o símbolo do tema |
| `IslandMore.cs` | Mudo do microfone (Ctrl+Alt+M), Claude Code na ilha (`Doca.exe --claude`/`--notify` por pipe), atalhos rápidos (recorte, seletor de cor, modo de energia) |
| `IslandExtras.cs` | Extras da ilha: prateleira de arquivos, histórico do que foi copiado, câmera/microfone em uso, downloads e timer |
| `Flyouts.cs` | Painéis de calendário, som, Wi-Fi e Bluetooth |
| `ControlCenter.cs` | Central de Controle, brilho por DDC/CI (`DdcMonitor`), modo escuro (`Theme`) |
| `Media.cs` | Música tocando (`NowPlaying`, API de mídia do Windows) e o player dos painéis |
| `Spotlight.cs` | Busca do Alt+Espaço: janela, ordem dos resultados, apps do Menu Iniciar, Configurações, contas |
| `SpotlightSources.cs` | O que mais a busca encontra: janelas, arquivos, copiados e comandos |
| `AppMenus.cs` | Menus do app (Win32, UI Automation ou menus padrão) |
| `JumpList.cs`, `LoginItems.cs` | Jump Lists dos apps no botão direito da Dock; "Abrir ao Iniciar Sessão" |
| `WindowTracker.cs` | Janelas abertas e tela cheia por monitor (WinEvent hooks) |
| `Tray.cs` | Bandeja do sistema (ManagedShell) e badges |
| `Preview.cs`, `Corners.cs`, `Hotkeys.cs` | Miniaturas DWM, cantos arredondados, Alt+` |
| `Audio.cs`, `Wlan.cs`, `Bluetooth.cs` | Core Audio, Wi-Fi nativo, rádios e dispositivos Bluetooth |
| `SafeFile.cs` | Gravação segura das preferências, com cópia de reserva |
| `AppBar.cs`, `Watchdog.cs`, `Program.cs` | Reserva de espaço, taskbar, recuperação |
