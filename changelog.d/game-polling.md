### Changed

- Fullscreen quiet mode checks devices more often as their battery approaches a warning. A USB connection change can now update charging status without waiting for the next scheduled check. The Razer BlackShark V2 Pro (2023) can also trigger a check through its 1532:0555 receiver when the charging cable changes.

- Charging clears the device's battery warning without starting Settings. The capsule uses less CPU for its animated highlight.

### Fixed

- When a USB cable is unplugged, repeated 100% readings on battery no longer trigger a false full battery alert.
