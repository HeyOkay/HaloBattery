### Fixed

- Halo starts again without admin rights when it runs through a junction, such as a Scoop install's `current` folder, or when its temporary folder sits behind one. Automatic updates stay off for such a copy, and when Halo notices the junction before downloading, that version isn't blocked: once the junction is gone, the next update check tries again.
