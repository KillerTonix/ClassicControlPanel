# LookGen: Windows 7 look-alike screens

Helper scripts for the look-first pass (`Views/Look/`). They are not part of the app build (`Tools\**` is excluded).

- `regen.sh` regenerates the eight property-sheet dialogs (`gendlg.py` from the dumps in `Tools/VmTest/out/ref/<Name>*.txt`), applies the hand-made parts (`patchdlg.py`: Folder Options Advanced settings list, list column headers, sub-dialog buttons) and registers the screens (`reg.py` writes `Views/Look/LookScreens.cs`). Always run the whole script: `patchdlg.py` expects freshly generated files.
- `gen_autoplay.py` generates `Views/Look/AutoPlayPage.xaml`.
- `montage.ps1 out.png "Name:x,y,w,h" ...` builds side-by-side crops; `edges.ps1` finds pixel edges in a screenshot; `measure.ps1` measures WPF text widths (used to calibrate `LookDialog.DialogFont`); `settings.ps1 <applet>` lists an applet's catalog settings.
- `pair.ps1 out.png "Left:x,y,w,h|Right:x,y,w,h" ...` puts a Windows 7 crop and ours side by side, one row per pair (crop `0,0,0,0` = whole image).
- `guest/` holds VM-side scripts for `Invoke-GuestUi`: `capall.ps1` captures reference dialogs and dumps (`arg.txt` = name filter, or `exe:<program>` for a dialog that isn't a Control Panel item, e.g. `exe:SystemPropertiesComputerName.exe` with `-High`), `showtab.ps1` shows one tab of an open property sheet for a host-side `Save-Shot`, and `icons3.ps1`/`icons4.ps1` render DLL icon sheets (identification only; never commit the sheets).
- Dialog font: `LookDialog` calibrates its Segoe UI size against a measured Windows 7 line. If a dialog's text runs wider or narrower than the original, measure a line's drawn width in its capture (the dark-pixel extent) and set `FontReference="<line>|<px>"` on it.
