import { readFileSync, appendFileSync } from 'node:fs';
import { moderate } from './moderate.mjs';

const { GH_TOKEN, GITHUB_REPOSITORY: repo, GITHUB_EVENT_NAME, GITHUB_EVENT_PATH, GITHUB_STEP_SUMMARY } = process.env;
const event = JSON.parse(readFileSync(GITHUB_EVENT_PATH, 'utf8'));
if (!GH_TOKEN || GITHUB_EVENT_NAME !== 'issue_comment' || repo !== event.repository.full_name ||
    !Number.isSafeInteger(event.issue.number) || !Number.isSafeInteger(event.comment.id)) {
  throw new Error('Expected a repository issue_comment event and a workflow token.');
}

// Never use a URL from a webhook or log response bodies, comment text or tokens.
async function api(path, body, accepted = []) {
  const target = path === '/graphql' ? path : '/repos/' + repo + path;
  const response = await fetch('https://api.github.com' + target, {
    method: body ? 'POST' : 'GET', redirect: 'error', signal: AbortSignal.timeout(10000),
    headers: { Authorization: 'Bearer ' + GH_TOKEN, 'Content-Type': 'application/json' },
    body: JSON.stringify(body)
  });
  if (accepted.includes(response.status)) return null;
  if (!response.ok) throw new Error('GitHub API returned HTTP ' + response.status);
  const data = await response.json();
  if (data.errors?.length) throw new Error('GitHub rejected the moderation query.');
  return data;
}

const link = 'https://github.com/' + repo + (event.issue.pull_request ? '/pull/' : '/issues/') +
  event.issue.number + '#issuecomment-' + event.comment.id;
let status = 'check failed - manual review required';
try {
  status = await moderate(event, api);
} finally {
  appendFileSync(GITHUB_STEP_SUMMARY, '### Comment moderation\n\n[View comment](' + link + ') - ' + status + '\n');
  if (status.includes('review')) console.log('::warning::' + status + ' - ' + link);
}
