### Added

- iRocks M49R on its receiver (`14A5:C018`, #748), read with the CompX power query on
  `ff02:0002`. The M31R keeps its own reader. Confirmed on hardware: the level is
  within 4 % of the iRocks app and charging shows.

### Changed

- Tests: the Pulsar/CompX reader enumerates eight vendor ids instead of seven (iRocks `14A5`
  added last), so the enumeration-count and cancellation tests expect 10 skipped lookups
  and cancel after `14A5`.
