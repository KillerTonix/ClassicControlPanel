# Classic Control Panel

A standalone WPF application that recreates the look and navigation of the **Windows 7 Control Panel** for Windows 7 SP1, Windows 8.1, Windows 10, and Windows 11.

The goal is to bring back the familiar Windows 7 Control Panel experience while keeping settings pages usable on newer versions of Windows. The application implements its own pages and uses Windows APIs and configuration stores directly instead of simply launching the legacy Control Panel applets.

## Features

- **Classic Windows 7-style interface** with the familiar navigation bar, breadcrumbs, category pages, links, and icons.
- **Three view modes:** Category, Large icons, and Small icons.
- **Navigation and search:** Back/Forward history, breadcrumb navigation, and Control Panel item search.
- **Data-driven applets:** a catalog of 39 applet definitions across 8 categories, with 180 setting and information entries.
- **Generic settings pages:** common controls such as checkboxes, option lists, dropdowns, sliders, and information tables are rendered from the catalog.
- **Dedicated dialogs** for settings that need a more specialized interface, including Display, Date and Time, Mouse, Sound, Personalization, and System.
- **Native Windows integration:** settings are read and applied through the Windows Registry, Win32 APIs, COM, WMI, and other supported system interfaces.
- **Administrative actions:** operations that require elevated permissions use Windows UAC elevation.
- **OS-aware behavior:** settings can be adjusted according to Windows version, edition, hardware, and available capabilities.
- **Windows icons:** the application can resolve icons from the running operating system. Optional user-provided icon overrides are supported.

## Control Panel categories

The catalog contains the eight classic Windows 7 categories:

1. System and Security
2. Network and Internet
3. Hardware and Sound
4. Programs
5. User Accounts and Family Safety
6. Appearance and Personalization
7. Clock, Language, and Region
8. Ease of Access

The catalog includes applets such as Action Center, Windows Firewall, Windows Update, Power Options, Network and Sharing Center, Devices and Printers, Display, Personalization, User Accounts, Mouse, Sound, Date and Time, and many others.

> **Compatibility note:** The available settings depend on the Windows version, edition, hardware, and system capabilities. Some legacy Windows features are not present on newer Windows releases, and some protected settings may be restricted by the operating system.

## Requirements

- Windows 7 SP1, Windows 8.1, Windows 10, or Windows 11.
- **.NET Framework 4.8** installed.
- For development: the .NET SDK and the **.NET Framework 4.8 Developer Pack / Targeting Pack**.

Windows 7 SP1 and Windows 8.1 installations may need .NET Framework 4.8 installed separately.

## Build and run

Build the project on Windows.

### Using the .NET CLI

Clone the repository:

```powershell
git clone https://github.com/KillerTonix/ClassicControlPanel.git
cd ClassicControlPanel
```

Build the application:

```powershell
dotnet build .\ClassicControlPanel.csproj --configuration Release
```

After a successful build, run:

```powershell
.\bin\Release\net48\ClassicControlPanel.exe
```

You can also open `ClassicControlPanel.slnx` or `ClassicControlPanel.csproj` in Visual Studio with the .NET desktop development workload and .NET Framework 4.8 targeting pack installed.

## Project structure

```text
ClassicControlPanel/
├── Data/
│   └── catalog.json          # Categories, applets, and setting definitions
├── Models/                   # Catalog and application models
├── Services/                 # Registry, Win32, WMI, and settings backends
├── Themes/                   # Windows 7-style resources and icons
├── ViewModels/               # MVVM state, navigation, and settings logic
├── Views/                    # Main window and reusable views
│   └── CustomDialogs/        # Specialized settings dialogs
├── Tools/
│   ├── UiTest/               # UI fit and layout test harness
│   └── VmTest/                # Windows 7 / Windows 8.1 VM test helpers
├── App.xaml
├── ClassicControlPanel.csproj
└── ClassicControlPanel.slnx
```

## How settings are implemented

Most setting definitions are stored in `Data/catalog.json`. Each entry describes the applet, control type, backend, current value source, and how changes should be applied.

The settings backend supports several implementation types, including:

- **Registry** — reads and writes Windows Registry values, with explicit 32-bit and 64-bit registry view handling.
- **Win32 / SPI** — uses native Windows APIs for system settings that require more than a Registry write.
- **API and COM** — integrates with Windows components through their supported interfaces.
- **WMI** — queries system and hardware information through `System.Management`.
- **Providers and commands** — supplies dynamic option lists and information tables, and runs a restricted set of supported Windows system tools.

Settings are staged in the UI and applied through the applet's **Apply** or **OK** workflow. Operations that need administrator rights request elevation through UAC.

The application is designed to implement its own settings UI and backends rather than depending on `control.exe`, legacy `.cpl` applets, or `shell:::{CLSID}` shortcuts for its built-in settings.

## UI testing

The repository includes a UI fit test harness that opens the application pages at different window sizes and checks for layout problems such as clipped or overlapping controls, trimmed text, and horizontal scrollbars.

Run the full UI test suite from the repository root:

```powershell
.\Tools\UiTest\run-ui-tests.ps1 -Full
```

The test report, screenshots, and contact sheets are written under:

```text
Tools/UiTest/out/results/
```

For backend testing on Windows 7 SP1 and Windows 8.1 virtual machines, see [Tools/VmTest/README.md](Tools/VmTest/README.md).

## Icon customization

The application first attempts to use the icons available on the current Windows installation. You can also provide your own icon overrides:

- `Themes/Icons/` — per-item `.png` or `.ico` overrides.
- `Themes/IconModules/` — optional resource modules supplied by the user.

See the README files in those directories for details. Windows system icon files are not bundled with the project.

## Development

The application uses WPF and the MVVM pattern. The catalog controls most generic applet content, while specialized dialogs live under `Views/CustomDialogs/`. Windows-specific operations are kept in `Services/` so that UI code does not need to handle Registry or Win32 details directly.

Contributions, bug reports, and suggestions are welcome through GitHub Issues and Pull Requests.
