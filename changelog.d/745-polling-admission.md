### Fixed

- A reader that has to wait its turn (another reader on the same receiver, or the
  concurrent-reader limit) is never counted as a failure and is read as soon as it
  gets its turn (#660). The C# app already behaved this way; a test now pins it.
