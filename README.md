# Foundry AI ChatBot 🤖⚡

A modern, high-performance desktop AI chat application built with **.NET 10 WPF**, powered by **Microsoft AI Foundry Local** (`Microsoft.AI.Foundry.Local`), with chat history stored locally in **SQLite** (`Microsoft.Data.Sqlite`), and packaged with an **Inno Setup** installer.

![.NET 10](https://img.shields.io/badge/.NET-10.0_WPF-512BD4?style=flat&logo=dotnet)
![AI Foundry Local](https://img.shields.io/badge/Microsoft_AI-Foundry_Local-0078D4?style=flat&logo=microsoft)
![SQLite](https://img.shields.io/badge/Database-SQLite_WAL-003B57?style=flat&logo=sqlite)
![Platform](https://img.shields.io/badge/Platform-Windows_x64-blue?style=flat&logo=windows)
![Installer](https://img.shields.io/badge/Installer-Inno_Setup_6-green?style=flat)

---

## ✨ Features

* **🎨 Fancy Modern UI**:
  * **Draggable & Resizable History Panel**: Takes ~40-50% of screen by default with a smooth draggable `GridSplitter`, letting you resize history to any width.
  * **Collapsible Panel**: Seamlessly toggle history panel open/closed via the "History" button or header chevrons.
  * **Prominent "New Chat" Action**: "✨ New Chat" button is located in the top header bar (always visible outside the panel) AND inside the panel.
  * **Standard & Custom Window Controls**: Explicit Minimize (`_`), Maximize/Restore (`□`), and Close (`✕`) buttons on the top bar plus standard Windows window frame, ensuring it fits cleanly on any screen resolution.
  * **Obsidian & Slate Theme**: Sleek dark aesthetic with glowing electric violet & indigo gradients (`#6366F1` / `#8B5CF6`).
  * **Interactive Welcome Screen**: Displays 4 quick starter prompt cards when opening a fresh conversation.
  * **Animated Thinking Indicator**: Pulsing dot animation while waiting for AI generation.
  * **Distinct Message Bubbles**: Gradient user message bubble with avatar, dark slate assistant card with model attribution and one-click copy to clipboard.
  * **Rich Markdown & Syntax-Highlighted Code Cards**: Renders headings, lists, inline code/links, and fenced code blocks with syntax highlighting and per-block "Copy code" buttons.
  * **Search, Rename, Edit, Regenerate & Export**: Search conversations and message history in SQLite, rename chats, edit & resend user prompts, regenerate assistant responses, and export conversations to Markdown (`.md`).
  * **Auto-Scrolling Stream**: Smooth real-time token streaming as the model responds (with configurable auto-scroll).
* **🧠 Microsoft AI Foundry Local (Tri-Mode AI Engine)**:
  1. **Foundry Local In-Process SDK**: Uses `Microsoft.AI.Foundry.Local` on-device runtime with real streaming (`CompleteChatStreamingAsync`), in-app catalog browsing, and progress-tracked model downloads.
  2. **Foundry Local REST API**: Connects to the local OpenAI-compatible REST server (default `http://localhost:5272/v1`) with optional DPAPI-encrypted Bearer API key authentication and `Temperature` / `Top-P` / `MaxTokens` controls.
  3. **Smart Demo / Offline Mode**: Instant, realistic simulated AI responses with code snippets, explanations, and advice if model weights are not yet downloaded on the host machine.
* **💾 Local SQLite History Persistence**:
  * Powered by the high-performance **`Microsoft.Data.Sqlite`** ADO.NET provider.
  * Uses **Write-Ahead Logging (`WAL`)** mode and foreign key constraints for lightning-fast, crash-resilient storage.
  * Automatically creates schema, indexes `(SessionId, Timestamp ASC)`, and performs cascading deletions when a session is removed.
  * Stored in `%LOCALAPPDATA%\FoundryChatBot\chat_history.db`.
* **📦 Professional Inno Setup Installer**:
  * Generates a compact, production-ready setup executable (`FoundryChatBot-Setup-v1.1.0.exe`).
  * Creates Start Menu and Desktop shortcuts, clean uninstaller, and modern wizard UI.
  * Automated with `build_installer.ps1`.

---

## 🗂️ Project Structure

```
d:\Study\foundry-chat-bot/
├── .github/
│   └── workflows/
│       ├── ci.yml                        # Continuous build & test workflow on push/PR to main
│       └── release.yml                   # Automated CI/CD build, test, and GitHub Release workflow
├── .gitignore                            # Comprehensive .NET / WPF / SQLite / Inno Setup gitignore
├── FoundryChatBot.slnx                   # .NET 10 solution file
├── implementation_plan.md                # Detailed architecture and implementation plan
├── README.md                             # Documentation and usage guide
├── build_installer.ps1                   # Automated publish & installer compilation script
├── installer/
│   ├── FoundryChatBot.iss                # Inno Setup 6 configuration script
│   └── Output/
│       └── FoundryChatBot-Setup-v1.1.0.exe # Ready-to-distribute Windows installer
├── src/
│   └── FoundryChatBot/
│       ├── FoundryChatBot.csproj         # .NET 10 WPF project targeting win-x64
│       ├── App.xaml                      # Application resources and merged style dictionaries
│       ├── App.xaml.cs                   # Application bootstrap and mutex lifecycle
│       ├── AssemblyInfo.cs               # WPF assembly theme info attributes
│       ├── MainWindow.xaml               # Fancy UI: Sidebar, Search, Message Stream, Prompt Dock
│       ├── MainWindow.xaml.cs            # WindowChrome, shortcuts, dialogs, export
│       ├── Controls/
│       │   ├── MarkdownMessageView.xaml
│       │   └── MarkdownMessageView.xaml.cs # Markdown & syntax-highlighted code card renderer
│       ├── Converters/
│       │   └── Converters.cs             # Visibility, alignment, and inverted boolean converters
│       ├── Models/
│       │   ├── ChatMessage.cs            # Message entity with streaming & edit state
│       │   ├── ConversationSession.cs    # Conversation session entity
│       │   └── FoundrySettings.cs        # User config (engine, DPAPI key, temperature/top-p/max tokens)
│       ├── Services/
│       │   ├── DpapiSecretProtector.cs   # Windows DPAPI encryption helper for API keys
│       │   ├── ISqliteHistoryService.cs  # SQLite persistence contract
│       │   ├── SqliteHistoryService.cs   # SQLite implementation with Microsoft.Data.Sqlite
│       │   ├── IFoundryAiService.cs      # AI streaming & model catalog contracts
│       │   ├── FoundryLocalService.cs    # In-process Microsoft.AI.Foundry.Local SDK integration
│       │   ├── FoundryRestService.cs     # Foundry Local OpenAI-compatible REST client
│       │   ├── FoundryDemoService.cs     # Fallback smart demo response generator
│       │   └── SettingsService.cs        # Thread-safe atomic JSON settings persistence
│       ├── Utilities/
│       │   ├── CodeHighlighter.cs        # Lightweight syntax tokenizer for code fences
│       │   └── MarkdownParser.cs         # Markdown block & inline parser
│       ├── ViewModels/
│       │   ├── ViewModelBase.cs          # INotifyPropertyChanged base
│       │   ├── RelayCommand.cs           # ICommand & AsyncRelayCommand implementations
│       │   └── MainViewModel.cs          # Primary ViewModel managing chat, search, export, state
│       ├── Views/
│       │   ├── RenameSessionDialog.xaml
│       │   ├── RenameSessionDialog.xaml.cs
│       │   ├── SettingsDialog.xaml       # Fancy Settings modal with model manager & auth
│       │   └── SettingsDialog.xaml.cs    # Settings logic, model download, and DB reset options
│       └── Resources/
│           ├── Icons.xaml                # Clean vector SVG path geometry icons
│           └── Styles.xaml               # Dark theme palette, custom scrollbars, buttons, cards
└── tests/
    └── FoundryChatBot.Tests/
        ├── FoundryChatBot.Tests.csproj   # xUnit test project targeting net10.0-windows
        ├── AdditionalServicesAndUiTests.cs
        ├── FoundryRestServiceTests.cs
        ├── MainViewModelTests.cs
        ├── MarkdownAndHighlighterTests.cs
        ├── SettingsServiceTests.cs
        └── SqliteHistoryServiceTests.cs
```

---

## 🚀 Prerequisites

* **Windows 10 / 11 (64-bit)**
* **.NET 10 Windows Desktop Runtime (x64)** (Required to run the installed or portable application)
* **.NET 10.0 SDK** (Required only for building and testing from source)
* **Inno Setup 6** (Optional: required only for recompiling the installer `.exe`)

---

## 🛠️ Getting Started

### 1. Run in Development Mode
```powershell
# Restore and run the WPF application
dotnet run --project src/FoundryChatBot -r win-x64
```

### 2. Publish Release Binaries
```powershell
dotnet publish src/FoundryChatBot -c Release -r win-x64 --self-contained false -o ./publish
```

### 3. Build the Inno Setup Installer
Run the automated packaging script:
```powershell
powershell -ExecutionPolicy Bypass -File .\build_installer.ps1
```
The compiled installer will be output to:
```
installer\Output\FoundryChatBot-Setup-v1.1.0.exe
```

---

## 💾 SQLite Database Schema

The application automatically provisions and maintains the SQLite database at:
`%LOCALAPPDATA%\FoundryChatBot\chat_history.db`

```sql
PRAGMA foreign_keys = ON;
PRAGMA journal_mode = WAL;

CREATE TABLE IF NOT EXISTS Sessions (
    Id TEXT PRIMARY KEY,
    Title TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    ModelAlias TEXT
);

CREATE TABLE IF NOT EXISTS Messages (
    Id TEXT PRIMARY KEY,
    SessionId TEXT NOT NULL,
    Role TEXT NOT NULL,
    Content TEXT NOT NULL,
    Timestamp TEXT NOT NULL,
    Status TEXT NOT NULL,
    FOREIGN KEY(SessionId) REFERENCES Sessions(Id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS idx_messages_session ON Messages(SessionId, Timestamp ASC);
```

---

## 🧠 Using Microsoft AI Foundry Local

Foundry Local enables private, zero-cloud on-device AI inference.

### Using Local Models with the CLI
To load a model into the local Foundry service or start the local REST server:
```bash
# Download (if needed) and load Microsoft's optimized small language model
foundry model load phi-3.5-mini

# Or start the local REST server
foundry server start --port 5272
```

### Switching Engine Modes in the App
Click the **⚙️ Settings** icon in the top right of the application:
1. **Demo Mode (Default)**: Immediate interactive responses with rich code blocks, explanations, and advice.
2. **Foundry Local SDK**: Connects directly to in-process ONNX Runtime / WinML with models like `phi-3.5-mini`.
3. **Foundry Local REST**: Points to `http://localhost:5272/v1` or custom OpenAI-compatible endpoints.

---

## 🚀 GitHub Release & CI/CD Workflow

The repository includes an automated GitHub Actions release workflow (`.github/workflows/release.yml`) that builds, packages, and publishes releases to GitHub.

### Triggering a Release

#### Option 1: Git Tag (Recommended)
Tag your commit with a semantic version prefixed with `v` and push the tag:
```bash
git tag v1.1.0
git push origin v1.1.0
```

#### Option 2: Manual Trigger via GitHub Actions UI
1. Navigate to the **Actions** tab in your GitHub repository.
2. Select the **Release** workflow in the left sidebar.
3. Click **Run workflow** and optionally provide:
   - **Release tag** (e.g. `v1.1.0`)
   - **Draft release** (`true`/`false`)
   - **Pre-release** (`true`/`false`)

### Generated Release Assets
Every release automatically generates and publishes:
* 📦 **`FoundryChatBot-Setup-v<version>.exe`** &mdash; Full Windows installer created with Inno Setup.
* 🗜️ **`FoundryChatBot-v<version>-win-x64.zip`** &mdash; Portable zip package for zero-install direct execution.
* 🔒 **`SHA256SUMS.txt`** &mdash; Cryptographic SHA-256 checksums to verify download authenticity.

---

## 📄 License
MIT License.
