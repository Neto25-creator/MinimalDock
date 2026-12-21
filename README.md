<div align="center">

# MinimalDock

**Dock minimalista, ultraleve e de alto desempenho para Windows 11.**  
Substitui a barra de tarefas padrão com segurança, animações fluidas de até **360 Hz (pronto para 300 Hz)** e **hibernação total em Modo Jogo**.

<p>
  <img src="https://img.shields.io/badge/Windows%2011-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET%208-WPF%20%2B%20Win32-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8" />
  <img src="https://img.shields.io/badge/Taxa%20de%20Atualiza%C3%A7%C3%A3o-At%C3%A9%20360%20Hz-10B981?style=for-the-badge" alt="Até 360 Hz" />
  <img src="https://img.shields.io/badge/Modo%20Jogo-0%25%20CPU%20%2F%200%25%20GPU-22C55E?style=for-the-badge" alt="Modo Jogo 0% CPU" />
  <img src="https://img.shields.io/badge/RAM%20Privada-~54%20MB-16181D?style=for-the-badge" alt="~54 MB RAM" />
</p>

<br />

<a href="https://github.com/Neto25-creator/MinimalDock/releases/latest/download/MinimalDock-Setup-1.0.0.exe">
  <img src="https://img.shields.io/badge/%E2%AC%87%EF%B8%8F%20%20BAIXAR%20INSTALADOR%20(.EXE)-v1.0.0%20%E2%80%A2%20Windows%2011%20x64-141519?style=for-the-badge&labelColor=2563EB" alt="Baixar MinimalDock Setup (.exe)" height="44" />
</a>

<br />
<sub>Instalador oficial em português (sem precisar de administrador e com desinstalador que restaura a barra original automaticamente).</sub>

<br /><br />

<img src="docs/media/hover-wave.gif" alt="Demonstração da animação de onda estilo Apple do MinimalDock" width="740" />

</div>

---

## Visão Geral

O **MinimalDock** foi projetado para quem quer o visual limpo e responsivo de uma dock flutuante no **Windows 11**, mas **sem abrir mão de desempenho** em jogos competitivos, monitores de alta taxa de atualização (144 Hz, 240 Hz, **300 Hz**) ou softwares pesados.

Diferente de docks feitas em Electron (que costumam consumir 200–350 MB de RAM e manter um navegador inteiro aberto em segundo plano), o MinimalDock roda nativamente em **C# (.NET 8) + WPF + APIs Win32/COM**, com arquitetura orientada a eventos e **hibernação automática em tela cheia**.

---

## Funcionalidades e Demonstrações

### 1. Visual Limpo e Animações Fluidas (até 360 Hz)
- **Formato pílula retangular** escura opaca (`#141519`) com borda sutil (`1 px`) e área externa 100% transparente (cliques fora da pílula passam direto para a área de trabalho).
- **Efeito de onda gaussiana no hover:** os ícones ampliam suavemente (`1.0x → 1.32x`), sobem poucos pixels e afastam delicadamente os vizinhos usando apenas transformações na GPU — **sem redimensionar a janela durante o hover** e **sem cap em 60 FPS** (detecta automaticamente a taxa real do monitor via `EnumDisplaySettings`).
- **Botões nativos à esquerda:** **Iniciar (Windows)** e **Pesquisar (lupa)** separados dos aplicativos por um divisor vertical discreto (`|`).
- **Ícones em alta definição sem flecha de atalho:** ao arrastar arquivos `.exe` ou atalhos `.lnk` da área de trabalho para a dock, o atalho é resolvido automaticamente para o executável real, removendo a flecha branca/azul e evitando ícones duplicados quando o app está aberto.
- **Reordenação por arraste e largura dinâmica:** arraste ícones horizontalmente para reorganizar; a pílula expande e contrai suavemente mantendo-se centralizada.

---

### 2. Modal Unificado da Engrenagem e Relógio Integrado

<div align="center">
  <img src="docs/media/gear-modal.gif" alt="Demonstração do modal da engrenagem com volume, controles nativos e configurações" width="740" />
</div>

- **Relógio na pílula** ao lado da engrenagem (`HH:mm`), com tooltip de data completa em português e clique direto para abrir a **Central de Notificações e Calendário nativos (`Win+N`)**.
- **Botão de engrenagem (`⚙`)** com rotação suave de `45°` abrindo um modal limpo acima da dock:
  - **Volume mestre real do Windows** via CoreAudio nativo (slider fluido + botão de mudo sincronizado).
  - **Grade 2×2 nativa do Windows 11:** **Painel Rápido** (`Win+A`: Wi-Fi, Bluetooth, brilho e dispositivos de som), **Avisos** (`Win+N`), **Rede** e **Bandeja** (revela temporariamente os ícones ocultos nativos por 10 s, sem gambiarras instáveis).
  - **Status de bateria** em tempo real (oculto automaticamente em desktops).
  - **Configurações da Dock:** toggle **Iniciar com o Windows**, adicionar aplicativo, restaurar escala padrão (`100%`) e **Restaurar barra e sair**.

---

### 3. Redimensionamento por Arraste e Modo Jogo (Hibernação Automática)

<div align="center">
  <img src="docs/media/resize-and-gamemode.gif" alt="Demonstração do redimensionamento por arraste e hibernação automática em Modo Jogo" width="740" />
</div>

- **Redimensionamento natural:** passe o mouse nas bordas esquerda, direita ou superior da pílula e arraste para ajustar a escala em tempo real entre **75% e 140%** — ícones, altura, espaçamento e área útil acompanham proporcionalmente.
- **Comportamento padrão do Windows:** a dock permanece visível abaixo de janelas maximizadas (reservando exatamente a altura necessária, sem vão nem tremor) e **desaparece automaticamente em tela cheia real**.

---

## Pensado para Máximo Desempenho (Modo Jogo)

O MinimalDock foi arquitetado para **nunca atrapalhar jogos ou cargas pesadas**:

| Recurso de Otimização | O que faz na prática |
| :--- | :--- |
| **Hibernação Total em Modo Jogo** | Ao detectar jogo (DirectX/Vulkan exclusivo ou *Borderless Fullscreen*) ou vídeo em tela cheia (`F11`), a dock **se oculta**, **desliga o loop de animações, relógio e hooks de janela**, reduz a prioridade do processo para `Idle` e **libera páginas de RAM** para o sistema (**0% GPU e ~0% CPU**). |
| **Zero Polling em Repouso** | Usa `RegisterShellHookWindow` e eventos nativos do Windows em vez de consultar janelas em loop. O loop gráfico (`CompositionTarget.Rendering`) só roda enquanto há animação ativa e se desliga sozinho no instante em que os ícones estabilizam. |
| **Hover 100% GPU (Zero Reflow)** | A onda de hover anima apenas `ScaleTransform` e `TranslateTransform`, sem redimensionar a janela nem recalcular sombras a cada quadro. |
| **Watchdog Ultraleve Separado** | Processo vigia dedicado (`MinimalDock.Watchdog.exe`) sem WPF, em prioridade `Idle`, consumindo apenas **~5,7 MB de RAM** e **0,0% de CPU**. |
| **Relógio Inteligente** | Sincronizado na virada exata do minuto (dispara apenas 1× a cada 60 segundos). |

### Consumo Real Medido (Windows 11 x64)

| Processo | RAM Privada (real) | Working Set (Gerenciador de Tarefas) | CPU em repouso | CPU / GPU em Modo Jogo |
| :--- | :---: | :---: | :---: | :---: |
| `MinimalDock.exe` | **~48,4 MB** | ~87,2 MB | ~0,5% | **~0% / 0%** *(hibernado)* |
| `MinimalDock.Watchdog.exe` | **~5,7 MB** | ~6,5 MB | **0,0%** | **0,0% / 0%** |
| **Total adicional** | **~54 MB** | **~94 MB** | **~0,5%** | **~0% / 0%** |

---

## Como Funciona por Baixo dos Panos

```mermaid
flowchart TD
    A["Shell Hook & Eventos Win32<br/>(janelas abertas, foco, tela cheia)"] --> B["Núcleo da Dock<br/>(estado, apps fixados + abertos)"]
    B --> C["Interface Pílula WPF (GPU)<br/>(onda até 360 Hz, arraste, relógio)"]
    B --> D["Taskbar & AppBar<br/>(autohide nativo + reserva exata)"]
    C --> E["Modal da Engrenagem<br/>(CoreAudio, controles nativos, bateria)"]
    F["MinimalDock.Watchdog.exe<br/>(~5,7 MB • 0% CPU)"] -.->|"Restaura taskbar se encerrar à força"| D
```

1. **Substituição segura da taskbar (sem matar o `explorer.exe`):** ativa `ABS_AUTOHIDE` + `SW_HIDE` na barra nativa do Windows (salvando o estado original) e registra uma única `AppBar` com a altura exata da pílula, evitando espaços vazios ou tremores em janelas maximizadas.
2. **Garantia de restauração (Watchdog):** o `MinimalDock.Watchdog.exe` dorme em espera passiva (`WaitForSingleObject`) monitorando o PID da dock. Se o processo principal for fechado normalmente, encerrado à força no Gerenciador de Tarefas ou sofrer qualquer falha, a barra padrão do Windows 11 volta imediatamente.
3. **Sem roubar foco (`WS_EX_NOACTIVATE`):** clicar em qualquer ícone da dock não tira o foco da janela atual, permitindo minimizar o app em foco com um clique e alternar entre múltiplas janelas de forma nativa.
4. **Recuperação manual de emergência:** caso queira restaurar a barra manualmente via terminal a qualquer momento:
   ```powershell
   MinimalDock.Watchdog.exe --restore-taskbar 0
   ```

---

## Instalação e Uso

### Instalação Recomendada (`.exe`)
1. Clique no botão **Baixar Instalador** no topo desta página (`MinimalDock-Setup-1.0.0.exe`).
2. Execute o instalador (não exige permissão de administrador; instala em `%LOCALAPPDATA%\Programs\MinimalDock`).
3. Opcionalmente, marque **Iniciar automaticamente com o Windows**.

### Dicas Rápidas de Uso
- **Fixar aplicativos:** arraste qualquer `.exe` ou atalho `.lnk` para cima da dock, clique com o botão direito em um app aberto → **Fixar na dock**, ou use `⚙ → Config. da Dock → Adicionar aplicativo...`.
- **Reordenar ícones:** clique e arraste o ícone horizontalmente.
- **Redimensionar a dock:** arraste a borda esquerda, direita ou superior da pílula.
- **Encerrar com segurança:** clique em `⚙ → Config. da Dock → Restaurar barra e sair`.
- **Desinstalar:** remova normalmente em *Configurações do Windows → Aplicativos Instalados* — o desinstalador fecha a dock e restaura a barra padrão automaticamente.

### Configurações Salvas
As preferências (escala e lista de apps fixados) ficam salvas localmente em:
```text
%APPDATA%\MinimalDock\config.json
```

---

## Como Compilar do Zero

### Pré-requisitos
- Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- *(Opcional, para gerar o instalador)* [Inno Setup 7](https://jrsoftware.org/isinfo.php)

### Build e Publicação
```powershell
# 1. Publicar a dock principal otimizada (ReadyToRun, self-contained)
dotnet publish MinimalDock.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o dist/app

# 2. Publicar o Watchdog ultraleve na mesma pasta (compartilha o runtime .NET)
dotnet publish Watchdog/MinimalDock.Watchdog.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o dist/app

# 3. (Opcional) Gerar o instalador MinimalDock-Setup-1.0.0.exe
& "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe" installer/MinimalDock.iss
```

---

## Estrutura do Projeto

```text
MinimalDock/
├── Models/
│   ├── DockConfig.cs               # Modelo de persistência (escala e apps fixados)
│   └── DockItemViewModel.cs        # Estado dos ícones, indicadores e física GPU
├── Services/
│   ├── AppBarService.cs            # Reserva exata de área útil e detecção de tela cheia
│   ├── AudioService.cs             # Controle mestre de volume via CoreAudio nativo
│   ├── ConfigService.cs            # Leitura/gravação do config.json e migração de .lnk
│   ├── IconExtractor.cs            # Extração de ícones HD (64x64/48x48) sem flecha
│   ├── ShortcutResolver.cs         # Resolução de atalhos .lnk para executáveis reais
│   ├── SystemControlsService.cs    # Iniciar, Pesquisa, Painel Rápido, Avisos, Bateria e Startup
│   ├── TaskbarService.cs           # Ocultação/restauração segura da taskbar + Watchdog
│   └── WindowTrackerService.cs     # Rastreamento via Shell Hook com Pause/Resume (Modo Jogo)
├── Watchdog/
│   ├── MinimalDock.Watchdog.csproj # Processo vigia isolado (sem WPF)
│   └── Program.cs                  # Espera passiva em prioridade Idle e restauração garantida
├── installer/
│   └── MinimalDock.iss             # Script do instalador e desinstalador seguro (Inno Setup)
├── docs/media/                     # GIFs demonstrativos do README
├── App.xaml / App.xaml.cs          # Detecção de Hz do monitor (até 360 Hz) e guarda de instância
└── MainWindow.xaml / .xaml.cs      # Interface pílula, animações GPU e modal da engrenagem
```
