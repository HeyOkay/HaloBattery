## What

<!-- One topic per PR. Link issues: Closes #123 -->

## Why

## How tested

<!-- Unit tests, and real hardware if you have it (which device). -->

## Risks

<!-- Other open PRs touching the same files, behaviour changes. -->

## Checklist

- [ ] Targets `pre-release` (not `main`)
- [ ] Tests added, including edge cases; the full suite passes
- [ ] Added one new `changelog.d/<topic>.md` file or requested `skip-changelog` for internal work
- [ ] New device: row in `docs/devices.md`, section in `docs/protocols.md`, protocol source named
- [ ] I read my own full diff and removed unrelated changes and debug code
- [ ] Affected behavior verified with the exact installed/running candidate before publication, or remaining live checks stated above
- [ ] Contributions use GPL-3.0-only with `LICENSE-EXCEPTION.txt`; existing copyright and third-party notices preserved
