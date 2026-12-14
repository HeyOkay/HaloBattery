### Added

- LeadJoy controllers such as the Saber Plus on their 2.4 GHz dongle in XInput mode
  (`4131:3519`, #728): the level and charging state are read from the dongle with the
  query LeadJoy's own tool uses, instead of Windows' "wired". Confirmed with a Saber Plus.
  When more than one LeadJoy device answers (the cable and the dongle share the id), the
  level is left unknown rather than taken from whichever one Windows lists first.
