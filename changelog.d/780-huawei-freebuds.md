### Added

- AirPods (experimental, off until turned on in Settings > Advanced > Compatibility):
  earbuds and case in 10 % steps from the advertisement AirPods broadcast over
  Bluetooth LE (#40). Earbud models only; AirPods Max, Beats and unknown models are
  not guessed. Another pair of the same model nearby can show instead of yours;
  signals weaker than -70 dBm are ignored.
- Google Fast Pair earbuds, e.g. Pixel Buds (experimental, off by default): earbuds
  and case from the battery values in their Fast Pair advertisement. The advertisement
  names no model, so the entries are called "Fast Pair earbuds".
- HUAWEI FreeBuds (experimental, off by default): earbuds and case from the earbuds'
  own battery answer over Bluetooth (#663). Tries connected earbuds whose Windows name
  contains "FreeBuds" or "HUAWEI", asks only for the battery, at most once every
  5 minutes, and closes the connection right after. Earbuds that don't answer keep
  Windows' own Bluetooth level. Confirmed with a FreeBuds Pro 5 (earbuds and case match
  Huawei's app); charging was not seen with the case on its cable.
- Both share one listen-only Bluetooth LE watcher (passive mode: nothing is sent,
  nothing connects). It runs only while at least one of them is on; turning a reader
  off stops it at once and forgets what it heard, and nothing heard before the PC
  went to sleep is shown after it wakes.
