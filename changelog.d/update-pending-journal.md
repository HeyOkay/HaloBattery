### Fixed

- An in-app update that was interrupted before it changed any file no longer blocks every later update with "Previous update cleanup or recovery is pending". The leftover record is cleared once the update helper is known to have stopped and it is verified that nothing was replaced.
