# CLAUDE.md — Classic Control Panel (Windows 7 UI for Windows 7–11)

## 1. Project Overview & Core Constraints
* **Goal:** Recreate the authentic **Windows 7 SP1 Control Panel** interface and full functionality as a standalone desktop application running on **Windows 7 SP1, Windows 8.1, Windows 10, and Windows 11**.
* **No Legacy `.cpl` / CLSID Dependencies:** Do **not** shell out to `control.exe`, `.cpl` files, or `shell:::{CLSID}` URIs for built-in settings. Every applet must render its own classic Windows 7 UI and read/write configuration directly via **Windows Registry**, **Win32 P/Invoke**, **COM**, or **WMI/CIM**.
* **Target Framework:** `.NET Framework 4.8` (`net48`) inside a **single SDK-style WPF `.csproj`** (`AnyCPU`, `<Prefer32Bit>false</Prefer32Bit>`, `<LangVersion>latest</LangVersion>`).
* **Zero `wmic.exe` / `msdt.exe`:** Never spawn deprecated Windows CLI tools. Use native `System.Management` (WMI) or direct `System32` binaries (`netsh`, `powercfg`, `w32tm`, `reagentc`, `sfc`, `dism`).

---

## 2. Single-Project Folder Structure
Keep the repository flat and clean inside one `.csproj`:

```text
ClassicControlPanel/
├── CLAUDE.md                        # Agent rules, roles, and execution protocol
├── ClassicControlPanel.csproj       # Single net48 WPF project (AnyCPU, Prefer32Bit=false)
├── app.manifest                     # PerMonitorV2 DPI + asInvoker UAC level
├── Data/
│   └── catalog.json                 # Windows 7 applet & Registry/API catalog
├── Themes/
│   └── Win7Classic.xaml             # Aero chrome, green headers/labels, blue links, hover states
├── Models/
│   └── CatalogItem.cs               # Metadata schema, dirty-state tracking, OS capability flags
├── Services/
│   ├── CapabilityProbe.cs           # OS version/edition, S3 vs S0ix sleep, UCPD.sys check
│   ├── RegistryService.cs           # 32/64-bit RegistryView router + rollback snapshots
│   ├── Win32Interop.cs              # P/Invoke (user32, shell32, PowrProf, advapi32, netapi32, setupapi)
│   ├── RefreshBroadcaster.cs        # WM_SETTINGCHANGE, WM_FONTCHANGE, SHChangeNotify
│   ├── UacHelper.cs                 # Self-elevation ("runas") for HKLM/service mutations
│   └── ShellIconService.cs          # Genuine OS icons (CLSID DefaultIcon / imageres / ddores) + user overrides
├── ViewModels/
│   ├── MainViewModel.cs             # Category/Large/Small Icons switcher, history stack, search
│   └── AppletViewModel.cs           # Data-driven setting binding + OK/Cancel/Apply lifecycle
└── Views/
    ├── MainWindow.xaml              # Circular Back/Forward, Breadcrumb bar, Refresh, Search box
    ├── CategoryHomeView.xaml        # 8 Windows 7 categories + blue sub-task links
    ├── IconGridView.xaml            # Row-major alphabetical Large (32px) & Small (16px) views
    ├── GenericSettingsView.xaml     # Auto-renders Registry checkboxes, radios, dropdowns, sliders
    └── CustomDialogs/               # Specialized UIs (Display, Mouse, Sound, Date/Time, System)
```

Test tooling lives outside the app build (excluded in the `.csproj`):

```text
├── .claude/agents/ui-tester.md      # @ui-tester subagent definition
├── Tools/UiTest/
│   ├── run-ui-tests.ps1             # Builds to Tools/UiTest/out/app, compiles + runs the harness
│   ├── UiFitHarness.cs              # Window-size fit checks, screenshots, report (C# 5, Framework csc)
│   └── out/                         # Generated: app build + results/report.md, sheets/, shots/
└── Tools/VmTest/                    # Runs the app in the Windows 7 VM "win7" (see its README.md)
    ├── vm.ps1                       # Host helpers: Deploy-App, Start-App, Invoke-GuestUi, Save-Shot, UAC keys
    └── guest/uia.ps1                # UI Automation helpers for guest test scripts (PowerShell 2.0)
```

Windows 7 backends (Explorer COM, netapi32, UAC flows) are verified in that VM, because the dev host is Windows 10. Every control the generic view renders needs an accessible name (`AutomationProperties.Name`, or a `ToString()` on row and option models). The VM tests find controls by those names, and so do screen readers.

---

## 3. Multi-Agent Roles & Responsibilities

When running tasks in parallel or sequential agent pipelines, strictly enforce these five boundaries:

### Agent 1: `@architect` (Orchestrator & Catalog Owner)
* **Scope:** `CLAUDE.md`, `ClassicControlPanel.csproj`, `app.manifest`, `Data/catalog.json`, `Models/*`.
* **Responsibilities:**
  * Maintain `catalog.json` schema integrity (`id`, `category`, `applet`, `backend_type`, `registry_hive`, `registry_path`, `api_or_command`, `refresh_mechanism`, `requires_admin`, `win11_status`; per category `links` for the home tile and `page` for the category page).
  * Setting helpers: `mirror_paths` (same value also written to further keys, e.g. AutoPlay's Windows 8+ `EventHandlersDefaultSelection`), `enabled_when` (`"other.id=value"`, greys a control while another setting's pending value differs), `requires_capability` (a `CapabilityProbe` token).
  * Applet sub-pages: `subpages` (`[{ "id", "title" }]`); a task or page link whose `section` names one opens that page in the frame with its own breadcrumb (`Display ▸ Screen Resolution`), and the UI harness tests it as `applet:<id>/<sub>`.
  * Controls beyond the basic ones: `choice_list` (editable provider table, one dropdown per row, written on Apply through `DataProviders.WriteRows`), `account_tile`, `link` (a task link; actions `account:<task>`, `applet:<id>`, `reset_defaults[:ids]`), `info_list` rows with `account` actions.
  * Define contracts between `Services/` and `ViewModels/` before implementation begins.
  * Review cross-layer changes to ensure no Win32 P/Invoke leaks into XAML code-behind or ViewModels.

### Agent 2: `@interop-engineer` (OS, Registry & Win32 Backend)
* **Scope:** `Services/*` (`CapabilityProbe.cs`, `RegistryService.cs`, `Win32Interop.cs`, `RefreshBroadcaster.cs`, `UacHelper.cs`).
* **Responsibilities:**
  * Implement explicit 32/64-bit Registry routing using `RegistryKey.OpenBaseKey(hive, RegistryView.Registry64 | Registry32)`—never hardcode `WOW6432Node` strings.
  * Ensure all P/Invoke structs use `IntPtr` for pointer/handle fields and compute `Marshal.SizeOf(typeof(T))` dynamically so 32-bit Windows 7 and 64-bit Windows 11 both work seamlessly.
  * Pair every Registry write with its required live OS notification (`WM_SETTINGCHANGE` for `"ShellState"`, `"Environment"`, `"intl"`, `"TraySettings"`, `"ImmersiveColorSet"`, or `SPIF_SENDCHANGE`).
  * Handle Windows 11 edge cases gracefully (`UCPD.sys` access denials on `UserChoice`/`TaskbarDa`, Home vs. Pro edition checks, Modern Standby `S0ix` power plans).
  * Notification area icons (`TrayNotifyService`): Explorer's undocumented `ITrayNotify` COM server lists the icons on Windows 7–10. On Windows 10 (verified on 22H2, build 19045) it rejects `SetPreference` from other processes with ERROR_NOT_FOUND, so the list is read-only there. Windows 11 22H2+ uses `HKCU\Control Panel\NotifyIconSettings\<id>\IsPromoted`. Pass `NOTIFYITEM` as a raw unmanaged copy: a by-ref managed struct crashed inside the proxy.
  * User accounts (`UserAccountService`, netapi32): only changing your own password runs unelevated. Renaming, account type, create and delete are `user_*` operations for the elevated helper. Another account's password is set only when the app already runs elevated, so passwords never go on a command line.

### Agent 3: `@ui-craftsman` (Windows 7 WPF Shell & Styling)
* **Scope:** `Themes/*`, `Views/*`, `ViewModels/*`.
* **Responsibilities:**
  * Replicate authentic Windows 7 Control Panel visual fidelity:
    * Top Aero navigation bar: circular blue Back/Forward buttons + dropdown, segmented Breadcrumb bar (`Control Panel ▸ All Control Panel Items`), adjacent Refresh button, and right-aligned `Search Control Panel` input.
    * Sub-header strip: `#003399` `"Adjust your computer's settings"` on the left; clickable `#0066CC` `"View by: Category / Large icons / Small icons ▾"` on the right.
    * **Category home = centered block:** a 700px block of two 350px columns centered in the window, with the header row aligned to that block.
    * **Category pages = left-aligned, not centered** (measured on Windows 7 SP1): content starts 19px right of the 200px left pane. Each applet has a 32px icon and a 12pt green title 12px to its right, with its task links flowing along one line, separated by 1×14px `#CFCFCF` bars (11px before, 10px after), and wrapping at 598px including the 10px after the last bar (a line of 582px is kept, 597px wraps). One line of links = 46px per applet; each further line adds 17px (18px with a UAC shield). Which applets a page lists, in what order, and with which links comes from the category's `"page"` in `catalog.json`, copied from the real Windows 7 page. It is not every applet tagged with the category, and an applet can show different links on different pages.
    * **Left task pane** (category and applet pages): 200px wide, `#DCE6F4`→`#E9F3FF`, labels in navy `#151C55` starting at x≈29, 15px lines. On category pages the current category is bold, with a 5px bullet at x=12; items are 23px apart (35px when the name wraps). UAC shields hang in the margin to the left of the label.
    * **Icon views = left-aligned, row-major** (measured on Windows 7 SP1): the header row spans the window (title 17px from the left) with a `#D6E5F5` line under it, and only the items scroll. Items run alphabetically left→right, then down, wrapping to the window width, at most 5 columns. Large icons: 250×50 cells, 32px icon, 12pt label wrapping at ~188px. Small icons: 240×25 cells, 16px icon, 9pt label. Labels and category titles are `#006E12` green; `#A8D8EB` border / `#F2F9FD`→`#DFF1FA` ice-blue hover highlight.
    * **Navigation bar is part of the frame** (like Windows 7 Explorer): the title bar draws no caption text or icon (`Win32Interop.HideCaptionTextAndIcon`); on Windows 7 Aero the glass is extended behind the bar, on Windows 7 Basic it is painted `GradientActiveCaption`/`GradientInactiveCaption`; Windows 8+ keeps the styled bar. Measured maximized at 1600 wide: 25px Back/Forward orbs at x 3 and 31 on a travel band; the address field from x 71 and the 242px search field ending 1px from the right edge, both 22px with a 1px white glow outside and a highlight inside, ~73% white (opaque on hover/focus); black 4×7 breadcrumb chevrons, including one after the address icon; the address icon is the current location's (category or applet) icon; the bar's bottom line is 34px below the client top. Leftmost breadcrumbs collapse behind a « when they don't fit. UAC shields are the stock `imageres.dll,-78` icon (loaded at startup; the vector `UacShield` in `Themes/Icons.xaml` is the fallback), so views reference `{DynamicResource UacShield}`.
    * **Category tiles** (measured, pixel-matched on Windows 7 SP1): links at a fixed 17px line height (18px with the 16px UAC shield); a tile shorter than its icon splits the spare height half above the title and half between title and links (`CategoryTextPanel`). Category icons are `imageres.dll` -195/-120/-196/-87/-88/-197/-144/-86 (identified by matching the real Windows 7 screen; same meaning on Windows 10).
    * **Conditional links:** a task link may carry `"when"` (a `CapabilityProbe` expression), e.g. `MobilePC` ("Connect to a projector" only on laptops/tablets) or `MultiLanguage` ("Change display language" only on editions that can change it).
    * **Header band:** below the navigation bar the Home and icon views have a pale `#F7FAFD`→white gradient (~54px); "View by:" is `#5A6779` and shares the title's baseline.
  * Build `GenericSettingsView.xaml` so any pure-Registry applet renders automatically from `catalog.json` without creating redundant XAML files.
  * Build dedicated dialogs in `Views/CustomDialogs/` only for applets requiring custom visuals (**Display**, **Mouse**, **Sound**, **Date & Time**, **System Overview**).
* **Design fidelity mandate — keep the original Windows 7 UI style:**
  * Every visual change must be checked against the real Windows 7 SP1 Control Panel. Compare at the same size, e.g. `run-ui-tests.ps1 -Sizes 1600x1200` next to a 1600×1200 Windows 7 screenshot. On a high-DPI host, WPF rounds the layout to device pixels, so 1x screenshots can be ±1px off; judge spacing in DIPs. When unsure, look it up: the designer **may use internet resources** for reference — Microsoft Learn (e.g. *Canonical Names of Control Panel Items* for CLSIDs/icons), the *Windows 7 UX Interaction Guidelines* (fonts, colors, spacing), and screenshots of the original UI. Prefer measured values (px, hex colors, Segoe UI 9pt) over guesses.
  * **Icons:** use the *genuine* icons of the running OS through `Services/ShellIconService.cs`, configured per applet/category with `icon_sources` in `catalog.json` (`clsid:{GUID}` → that item's `DefaultIcon`, then a `res:module,-id` fallback from `imageres.dll` / `ddores.dll` / `shell32.dll`). On Windows 7 this yields the original artwork. The vector glyphs in `Themes/Icons.xaml` are only the last fallback.
  * **Asset licensing:** reference material from the internet is fine, and openly licensed assets may be bundled with attribution. **Never download or bundle Microsoft's Windows icon/bitmap files** (icon packs, extracted `.ico`/`.png`, copied DLLs); they are not redistributable. Users may supply their own via `Themes/Icons/` (per-item `.png`/`.ico`) or `Themes/IconModules/` (resource DLLs from their own Windows 7 install) — see the READMEs there.
  * Icon sources must never load `.cpl` modules (the resolver skips them) or launch the item; reading a CLSID's `DefaultIcon` is read-only.
  * Use the merged Aero theme (`PresentationFramework.Aero`) for stock controls so buttons, tabs, checkboxes and combo boxes look like Windows 7 on every OS; property-sheet dialogs use the classic dialog frame (`Win32Interop.ApplyDialogFrame`: no caption icon, no min/max).
  * Verify visually: render the changed screens (e.g. `RenderTargetBitmap` from a test harness) and compare against the original before calling the change done.

### Agent 4: `@qa-verifier` (Compatibility, Safety & Audit)
* **Scope:** Build verification, static analysis, and OS compatibility checklists.
* **Responsibilities:**
  * Verify zero references to `.cpl`, `control.exe`, `shell:::`, `ms-settings:`, `wmic.exe`, or `msdt.exe`. (Allowed exception: the `.cpl` extension constant in `ShellIconService` that *excludes* those modules from icon loading.)
  * Verify no Microsoft icon/bitmap/DLL files are committed or copied to the output (only the `README.txt` files under `Themes/Icons/` and `Themes/IconModules/`).
  * Verify every `HKLM` or service-mutating action is tagged `requires_admin: true`, displays a UAC shield badge in the UI, and triggers `UacHelper` elevation cleanly.
  * Ensure every dialog implements classic `OK` / `Cancel` / `Apply` dirty-state tracking (and a 15-second auto-revert safety timer for screen resolution changes).

### Agent 5: `@ui-tester` (UI Fit & Visual Testing)
* **Scope:** `Tools/UiTest/*` and `.claude/agents/ui-tester.md` only. Reads everything; never edits app code. Findings go to `@ui-craftsman`.
* **Responsibilities:**
  * Run `Tools\UiTest\run-ui-tests.ps1` after every UI change. It opens every page at several window sizes (`min` = MainWindow MinWidth×MinHeight, 800×600, 1024×768, 1366×768, 1920×1080, 2560×1440) and every dialog tab.
  * Automatically flag clipped, hidden, overlapping and off-center content, plus trimmed text, horizontal scrollbars, binding errors and exceptions.
  * Check every finding against its outlined screenshot, and fix false positives in the harness rather than ignoring them.
  * Review the per-view contact sheets against the original Windows 7 Control Panel for what automation can't judge: balance at large sizes, wrapping, colors, icon sharpness at `-Scale 1.5`.
  * Report a PASS/FAIL verdict and a findings table: view, sizes, element, absolute screenshot path and a suggested fix.

---

## 4. Agent Execution Logic & Workflow

Follow this exact state machine for every feature or applet batch:

1. **Plan (`@architect`):**
   * Inspect target entries in `Data/catalog.json`.
   * Classify each applet as **`Generic`** (rendered via `GenericSettingsView.xaml`) or **`Custom`** (requires a dedicated view in `Views/CustomDialogs/`).
   * Output the exact Registry paths, P/Invoke signatures, and refresh hooks required.
2. **Backend First (`@interop-engineer`):**
   * Implement and expose typed methods in `Services/` (`Read`, `Write`, `ApplyRefresh`).
   * Wrap `UCPD.sys` or edition-restricted calls in `CapabilityProbe` checks so restricted settings degrade gracefully with an informational banner rather than crashing.
3. **Frontend & Binding (`@ui-craftsman`):**
   * Wire `AppletViewModel` to the `Services/` methods using MVVM (`INotifyPropertyChanged`, `ICommand`, dirty-state tracking).
   * Match Windows 7 typography (`Segoe UI`), spacing, and hover states from `Themes/Win7Classic.xaml`.
4. **Audit & Verify (`@qa-verifier`):**
   * Confirm the project compiles cleanly against `net48`.
   * Check that `Apply` writes + broadcasts immediately without requiring an `explorer.exe` restart or reboot (unless explicitly flagged `RebootRequired`).
5. **UI Fit & Visual Test (`@ui-tester`):**
   * Run `Tools\UiTest\run-ui-tests.ps1` (scoped with `-Views` to the changed screens; `-Full` before a release) and review the report and contact sheets.
   * Any ERROR (clipped, hidden, overlapping, off-center, binding) goes back to `@ui-craftsman`; the change is done only when the suite passes or every remaining finding is explained.

---

## 5. Non-Negotiable Coding Standards
* **C# Language Target:** `.NET Framework 4.8` BCL only (`System.Web.Script.Serialization` or `DataContractJsonSerializer` for zero-dependency JSON parsing, or a single lightweight JSON package if approved). Avoid `.NET Core / .NET 5+`-only APIs (`System.Text.Json`, `OperatingSystem.IsWindows()`, `Registry.SetValue` overloads missing in `net48`).
* **Thread Safety:** Never block the WPF UI thread during WMI queries, Windows Update scans, or DISM feature enumeration—always run OS probes asynchronously via `Task.Run` and marshal updates back to `Dispatcher`.
* **Safe Defaults:** Never modify system-wide `HKLM` keys on app startup; only mutate Registry/Win32 state when the user explicitly clicks **Apply** or **OK**.