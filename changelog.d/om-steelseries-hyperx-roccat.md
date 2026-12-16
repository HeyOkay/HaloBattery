### Added

- Show the battery level and charging state of the HyperX Pulsefire Haste 2 S on its
  2.4 GHz receiver and on its USB cable (untested on hardware).

### Changed

- ROCCAT Kone Pro Air: show the exact battery percentage instead of the value rounded
  down to 10 %, and take the charging state from the mouse's own charging flag instead
  of assuming the USB cable always charges it (untested on hardware).

### Fixed

- SteelSeries Aerox 5 Wireless and Aerox 9 Wireless: a fully charged mouse now shows
  100 % instead of disappearing.
- SteelSeries Rival 3 Wireless Gen 2: the charging state is shown as unknown, since this
  model's battery reply carries no charging flag.
