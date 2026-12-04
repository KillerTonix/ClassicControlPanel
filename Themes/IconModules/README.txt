Classic Control Panel - icon resource modules
=============================================

The app loads icons from Windows resource modules such as imageres.dll,
ddores.dll, shell32.dll and the Control Panel item DLLs (themecpl.dll,
powercpl.dll, ...).

If a module with the same file name is placed in this folder, its icons are
used instead of the running system's copy. This lets you see the original
Windows 7 icons on Windows 8.1, 10 or 11 by copying the modules from a
Windows 7 installation you are licensed to use. The files are only read as
icon data and are never executed.

Typical modules: imageres.dll, ddores.dll, shell32.dll, ActionCenterCPL.dll,
themecpl.dll, powercpl.dll, usercpl.dll, netcenter.dll, DeviceCenter.dll,
FirewallControlPanel.dll, accessibilitycpl.dll, DiagCpl.dll, sdcpl.dll, Vault.dll

If an icon is missing from a supplied module, the system's copy is used.
The app does not ship or download these files.
