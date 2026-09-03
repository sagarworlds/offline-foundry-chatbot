# Implementation Plan: .NET 10 WPF Foundry Local Chat App (with SQLite History)

Develop a modern, high-performance desktop chat application built with **.NET 10 WPF**, powered by **Microsoft AI Foundry Local** (`Microsoft.AI.Foundry.Local`), with chat history stored in **SQLite** (`Microsoft.Data.Sqlite`), packaged with an **Inno Setup** installer, comprehensive `.gitignore`, and full documentation.

---

## Enhanced UI Layout Specifications

1. **Draggable & Resizable History Panel (~40-50% width)**:
   - Initial width set to 440px (~40-50% proportional layout).
   - Draggable vertical `GridSplitter` allowing the user to resize history to any desired width.
2. **Collapsible History Panel**:
   - Easily toggled via top bar "History" button or header chevron.
   - Remembers previous dragged width when restored.
3. **Prominent "New Chat" Buttons**:
   - Placed in top header bar (always visible outside the panel).
   - Placed at the top of the history panel.
4. **Window Fitting & Controls**:
   - Optimized window bounds (700x1100, min 520x780) to fit standard laptop/desktop resolutions.
   - Top-bar window controls: Minimize (`_`), Maximize/Restore (`□`), Close (`✕`).
5. **Database Architecture (SQLite)**:
   - Chat history and conversation sessions stored in `%LOCALAPPDATA%\FoundryChatBot\chat_history.db` using `Microsoft.Data.Sqlite` in WAL mode.
6. **Foundry Local Tri-Mode Engine**:
   - In-Process Foundry Local SDK, Local REST service, and Smart Demo/Offline mode.

---

## Solution Structure
```
d:\Study\foundry-chat-bot/
├── FoundryChatBot.sln                  # Root solution file
├── .gitignore                          # Comprehensive .NET / WPF / SQLite / Inno Setup gitignore
├── implementation_plan.md              # Implementation plan (at root)
├── README.md                           # App overview, architecture, setup & build instructions
├── build_installer.ps1                 # Automated publish & installer compilation script
├── installer/
│   ├── FoundryChatBot.iss              # Inno Setup 6 configuration script
│   └── Output/
│       └── FoundryChatBot-Setup-v1.0.0.exe # Ready-to-distribute installer
└── src/
    └── FoundryChatBot/
        ├── FoundryChatBot.csproj       # .NET 10 WPF project targeting win-x64
        ├── App.xaml                    # Application resources and styles
        ├── App.xaml.cs                 # Global crash handler and startup logic
        ├── MainWindow.xaml             # Fancy UI: Resizable History, Top App Bar, Chat Stream
        ├── MainWindow.xaml.cs          # Splitter state, auto-scroll, keybindings, window controls
        ├── Models/                     # ChatMessage, ConversationSession, FoundrySettings
        ├── Services/                   # SQLite, Foundry Local SDK, REST, Demo, Settings
        ├── ViewModels/                 # MainViewModel, ViewModelBase, RelayCommand
        ├── Views/                      # SettingsDialog
        └── Resources/                  # Icons.xaml, Styles.xaml
```
