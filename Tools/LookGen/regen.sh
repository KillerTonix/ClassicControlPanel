#!/bin/sh
# Regenerate every look-alike dialog from its Windows 7 dump, then apply the hand patches and re-register the screens.
set -e
cd /c/Users/Artur/source/repos/ClassicControlPanel
P=/c/Users/Artur/source/repos/ClassicControlPanel/Tools/LookGen
while read ref id cls; do
  python "$P/gendlg.py" "$ref" "$id" "$cls" | cut -c1-160
done <<EOF
Folder_Options folder_options FolderOptionsDialog
Keyboard keyboard KeyboardDialog
Taskbar_and_Start_Menu taskbar TaskbarDialog
Region_and_Language region RegionDialog
Internet_Options internet_options InternetOptionsDialog
Color_Management color_management ColorManagementDialog
Indexing_Options indexing_options IndexingOptionsDialog
Phone_and_Modem phone_modem PhoneModemDialog
EOF
python "$P/patchdlg.py"
python "$P/reg.py"
echo regenerated
