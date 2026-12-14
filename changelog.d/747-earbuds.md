### Added

- AirPods (experimental, off until turned on in Settings > Advanced > Compatibility):
  earbuds and case in 10 % steps from the advertisement AirPods broadcast over
  Bluetooth LE (#40). Earbud models only; AirPods Max, Beats and unknown models are
  not guessed. Another pair of the same model nearby can show instead of yours;
  signals weaker than -70 dBm are ignored.
- Google Fast Pair earbuds, e.g. Pixel Buds (experimental, off by default): earbuds
  and case from the battery values in their Fast Pair advertisement. The advertisement
  names no model, so the entries are called "Fast Pair earbuds".
- Both share one listen-only Bluetooth LE watcher (passive mode: nothing is sent,
  nothing connects). It runs only while at least one of them is on; turning a reader
  off stops it at once and forgets what it heard, and nothing heard before the PC
  went to sleep is shown after it wakes.
