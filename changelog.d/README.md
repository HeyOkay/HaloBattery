# Pending changes

For each pull request with a user-visible change, add one file here. Use a
unique lowercase topic such as `lenovo-legion-m410.md`. A PR number prefix
is optional. Leave the root changelog and other contributors' files alone.

The required Tests job expects exactly one new fragment in the PR diff.
Editing this README or an existing fragment does not count. For documentation,
tests, or maintenance with no user-visible change, ask a maintainer to apply
`skip-changelog`. Adding or removing the label triggers a fresh check.
Every fragment must still be valid, even with the label.

```markdown
### Added

- Show the battery level of the Lenovo Legion M410 over USB and its receiver.

### Fixed

- Keep a single icon when switching between the two connections.
```

Use only the headings you need, once each: `Added`, `Changed`, `Deprecated`,
`Removed`, `Fixed`, `Security`. Start each item with `- ` and indent wrapped
lines by two spaces. Write for users. Put protocol details in `docs/protocols.md`.

Run `./tools/changelog.ps1` from the repository root in PowerShell 7.2+ to
preview all pending entries. CI orders entries by filename within each heading.
Only the maintainer preparing a [release](../docs/building.md#prepare-the-changelog)
folds these files into `CHANGELOG.md`.
