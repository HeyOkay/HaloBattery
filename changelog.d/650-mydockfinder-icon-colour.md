### Fixed

- With MyDockFinder, the icon colour now follows the colour MyDockFinder uses
  for its menu bar text, read from the logo and app name at the bar's left end,
  and from its clock when those can't be read. Before, the colour was guessed
  from the wallpaper and windows, so the icons could be black on a bar with
  white text, and could flash black for a moment on Start or Alt+Tab (#650).
  Only the bar itself is read: an end of the bar that a window covers, even
  partly, is ignored, and while its text can't be read the icons keep the last
  colour read from it, also after switching Icon colour to White or Black and
  back. Diagnostics now show which
  rule set the colour.
