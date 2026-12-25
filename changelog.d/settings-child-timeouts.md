### Fixed

- Exit now completes when the Settings window process has stopped responding, instead of doing nothing for about 45 seconds and leaving Settings unusable until the app was ended from Task Manager.
- A Settings window process that started but never connected is ended at once. It no longer makes later attempts to open Settings fail or holds back automatic updates.
- An in-app update now waits long enough for the app to finish closing an unresponsive Settings window.
