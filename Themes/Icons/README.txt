Classic Control Panel - icon overrides
======================================

By default every applet and category shows the genuine icon of the Windows
version the app runs on (read from the system's own resource files). On
Windows 7 that is the original Windows 7 artwork.

To use different artwork, put an image in this folder named after the item:

  Applets:     <applet id>.png  or  <applet id>.ico      e.g.  mouse.ico, system.png
  Categories:  category.<category id>.png / .ico         e.g.  category.appearance.ico
  Address bar: controlpanel.png / .ico

Applet and category ids are the "id" values in Data\catalog.json.
.ico files may contain several sizes; the closest size at or above the one
displayed (16, 32 or 48 px, multiplied by the display scale) is used.
Override files are used before any other source. Restart the app after adding files.

Only add artwork you have the right to use. The app does not ship or
download Windows icon files.
