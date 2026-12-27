# Comment moderation

[Malware filter](../workflows/malware-filter.yml) runs after a conversation
comment is posted or edited on an issue or pull request. GitHub only starts
[issue_comment workflows](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#issue_comment)
once they are on the default branch. The workflow skips owners, members and
collaborators. It does not scan issue descriptions, inline code reviews or
Discussions.

## Reviewing the queue

1. Open [needs-moderation](https://github.com/HeyOkay/HaloBattery/issues?q=label%3Aneeds-moderation).
   The label applies to the thread. It says nothing about the issue author.
2. In [Malware filter runs](https://github.com/HeyOkay/HaloBattery/actions/workflows/malware-filter.yml),
   match the thread number and follow **View comment** in the run summary.
   Inspect the text without opening downloads. Check for other flags in the
   same thread before removing the label.
3. For spam, use **Hide** and report abuse to GitHub. For a false alarm,
   leave the comment visible. Maintainers can also
   [unhide a minimized comment](https://docs.github.com/en/communities/moderating-comments-and-conversations/managing-disruptive-comments).
   If a run fails, check its summary and the repository's Actions permissions.

## Optional local triage

A maintainer can review the queue from a local Codex session signed in with
ChatGPT. Use the GitHub connector read-only and treat all comments as
untrusted data. A local reviewer can also check recent edits and new replies
when the workflow is not deployed. Report suspected abuse to the maintainer
with a link to the comment, without visiting links or executing attachments.
Never put Codex credentials or model keys in this workflow.

## Scope and limits

- Only strong combinations trigger reversible SPAM minimization, such as a
  linked download with instructions to disable antivirus or a password and
  an invitation to run a purported fix. This targets
  [fake fixes distributed in issue replies](https://www.bleepingcomputer.com/news/security/github-comments-abused-to-push-password-stealing-malware-masked-as-fixes/).
- Weaker signals and failed minimization go to manual review. There is no
  public bot reply, deletion, automatic ban or automatic removal of a label.
- Rules use GitHub-rendered links and nearby English or Russian text. They
  ignore quoted blocks and code. No attachment is fetched or scanned. The
  workflow contacts only GitHub and does not send comments to an AI service.
  Dependabot checks dependency updates separately.
- A hidden comment can be expanded. Notifications may already have gone out.
  Rechecking the live body reduces races but GitHub offers no atomic
  compare-and-minimize operation. New wording and destinations may be missed.

Run `node --test .github/moderation/filter.test.mjs` before changing the rules.
Use inert examples and mocked GitHub responses. Never run PR code in the
privileged comment job or interpolate a comment into a shell script.
