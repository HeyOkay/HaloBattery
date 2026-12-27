import { classify } from './filter.mjs';

const label = 'needs-moderation';
const query = `query($id: ID!) {
  node(id: $id) {
    ... on IssueComment { body bodyHTML isMinimized viewerCanMinimize updatedAt }
  }
}`;
const hide = `mutation($id: ID!) {
  minimizeComment(input: {subjectId: $id, classifier: SPAM}) {
    minimizedComment { isMinimized }
  }
}`;

// Sync the label lazily. Only add this marker, never replace labels or clear other cases.
async function enqueue(api, issue) {
  const marker = await api('/labels/' + label, undefined, [404]);
  if (!marker) {
    // A concurrent run may have created the same label between GET and POST.
    const created = await api('/labels', {
      name: label, color: 'FFB900', description: 'Review a flagged comment in the Malware filter Actions run'
    }, [422]);
    if (!created) await api('/labels/' + label);
  }
  await api('/issues/' + issue + '/labels', { labels: [label] });
}

export async function moderate(event, api) {
  const { comment, issue } = event;
  if (!['created', 'edited'].includes(event.action) ||
      ['OWNER', 'MEMBER', 'COLLABORATOR'].includes(comment.author_association)) return 'skipped';
  const variables = { id: comment.node_id };
  const read = async () => (await api('/graphql', { query, variables })).data.node;
  const current = await read();
  if (!current || current.isMinimized || current.body !== comment.body) return 'skipped';
  const result = classify(current.bodyHTML);
  if (result === 'allow') return 'allow';

  // An old job must not minimize a replacement comment or override a moderator.
  const latest = await read();
  if (!latest || latest.isMinimized || latest.body !== current.body ||
      latest.updatedAt !== current.updatedAt) return 'skipped';
  if (result === 'hide' && latest.viewerCanMinimize) {
    try {
      const response = await api('/graphql', { query: hide, variables });
      if (response.data.minimizeComment.minimizedComment.isMinimized) return 'hidden';
    } catch {
      // If GitHub declines moderation, preserve a human review path.
    }
  }
  await enqueue(api, issue.number);
  return result === 'hide' ? 'review (automatic hiding unavailable)' : 'review';
}
