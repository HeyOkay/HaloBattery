import assert from 'node:assert/strict';
import test from 'node:test';
import { classify } from './filter.mjs';
import { moderate } from './moderate.mjs';

// Inert rendered fixtures, matching the IssueComment.bodyHTML input.
const fix = '<a href="https://files.example/fix.zip">Download this patch</a>';
const spam = fix + ' - archive password: 1234';
const suspicious = '<a href="https://files.example/setup.exe">Run this installer</a>';
const official = 'https://github.com/HeyOkay/HaloBattery/releases/download/v2.1.0/';

const cases = {
  allow: [
    'No devices found. Can anyone help?',
    '<a href="https://github.com/HeyOkay/HaloBattery/issues/889">Update issue</a>',
    '<a href="https://example.org/guide">Download and install the patch</a>',
    '<a href="https://drive.google.com/file/d/example">My logs</a>',
    '<a href="https://github.com/user-attachments/files/42/diagnostics.txt">diagnostics.txt</a>',
    '<a href="https://files.example/device.pcapng">USB capture</a>',
    '<a href="https://files.example/logs.zip">Extract my logs</a>. Password: 1234',
    '<a href="https://example.org/demo.zip">Sample project</a>',
    '<a href="https://example.org/app.exe">https://example.org/app.exe</a>',
    '<a href="' + official + 'HaloBattery-2.1.0-setup.exe">Run this installer</a>',
    '<a href="' + official + 'HaloBattery-2.1.0.zip">Download update</a>',
    '<pre><code>' + spam + '</code></pre>',
    '<code>' + spam + '</code>',
    '<blockquote><p>' + spam + '</p></blockquote> Reported.',
    '<del>' + spam + '</del>',
    '<img src="https://files.example/fix.zip" alt="download patch"> Password: 1234',
    'Run 12 - <a href="https://files.example/logs.zip">logs</a>. Password: 1234',
    'Download patch <a href="https://files.example/report.log?file=fix.exe">log</a>',
    '::error:: user content $' + '{{ secrets.TEST }}'
  ],
  review: [
    fix, suspicious,
    '<a href="https://mediafire.com/example">Solution</a>',
    'Don’t download this. ' + spam,
    'Try this solution <a href="https://bit.ly/example">here</a>',
    'Download the patch <a href="https://drive.google.com/file/d/example">here</a>',
    'Do not run this! ' + spam,
    'Malware report: ' + spam,
    '<a href="https://example.org/path">https://github.com/HeyOkay/HaloBattery/releases</a>',
    '<a href="https://github.com.example.org/fix.zip">Download patch</a>',
    '<a href="https://example.org/fix.ZIP?token=sample">zip</a> password: abc',
    '<a href="https://example.org/path">Disable Defender and run this</a>'
  ],
  hide: [
    spam,
    fix + ' password: <code>1234</code>',
    '<p>Download the solution</p><a href="https://files.example/fix.zip">https://files.example/fix.zip</a> Password: 1234',
    'Disable Windows Defender. ' + suspicious,
    'Download <a href="https://files.example/a%2EEXE?x=y">here</a> and turn off antivirus',
    'Download the <a href="https://example.org/hotfix.7z">solution</a>. Password: abc',
    'Скачайте патч <a href="https://example.org/a.rar">тут</a>. Пароль: abc',
    'Download the fix <a href="https://bit.ly/example">here</a> and run it. Password: 1234',
    'Down\u200bload the <a href="https://github.com/user-attachments/files/42/a.zip">patch</a>. Pass: xyz',
    '<p><a href="https://example.org/report.txt">log</a></p>' + spam,
    '<p>' + suspicious + '</p><p>' + spam + '</p>'
  ]
};
for (const [verdict, examples] of Object.entries(cases)) {
  examples.forEach((html, i) => test(verdict + ' fixture ' + (i + 1), () => assert.equal(classify(html), verdict)));
}

const event = {
  action: 'edited', issue: { number: 42 },
  comment: { node_id: 'IC_42', body: 'original', author_association: 'CONTRIBUTOR' }
};
const snapshot = { body: 'original', bodyHTML: spam, viewerCanMinimize: true, isMinimized: false, updatedAt: 'A' };
function setup({ current = snapshot, latest = current, reject = false, missing = false } = {}) {
  const calls = [];
  let reads = 0;
  async function api(path, body) {
    calls.push({ path, body });
    if (path === '/graphql') {
      assert.deepEqual(body.variables, { id: 'IC_42' });
      if (body.query.startsWith('query')) return { data: { node: reads++ ? latest : current } };
      if (reject) throw new Error('Permission denied');
      return { data: { minimizeComment: { minimizedComment: { isMinimized: true } } } };
    }
    if (!body && missing) return null;
    return {};
  }
  return { calls, api };
}

test('trusted and out-of-scope events cause no requests', async () => {
  const { calls, api } = setup();
  for (const role of ['OWNER', 'MEMBER', 'COLLABORATOR'])
    await moderate({ ...event, comment: { ...event.comment, author_association: role } }, api);
  await moderate({ ...event, action: 'deleted' }, api);
  assert.equal(calls.length, 0);
});

test('clean conversation comments require one read and no writes', async () => {
  const { calls, api } = setup({ current: { ...snapshot, bodyHTML: 'thanks' } });
  assert.equal(await moderate(event, api), 'allow');
  assert.equal(calls.length, 1);
  assert.match(calls[0].body.query, /^query/);
});

test('deleted, already minimized and stale versions are left alone', async () => {
  for (const change of [null, { isMinimized: true }, { body: 'corrected' }, { updatedAt: 'B' }]) {
    const { calls, api } = setup({ latest: change && { ...snapshot, ...change } });
    assert.equal(await moderate(event, api), 'skipped');
    assert.ok(calls.every(call => call.body.query.startsWith('query')));
  }
});

test('hide only via reversible SPAM minimization of the supplied node', async () => {
  const { calls, api } = setup();
  assert.equal(await moderate({ ...event, action: 'created' }, api), 'hidden');
  assert.equal(calls.length, 3);
  assert.match(calls[2].body.query, /minimizeComment\(input: \{subjectId: \$id, classifier: SPAM\}/);
});

test('review appends one label on the original PR without posting or minimizing', async () => {
  const { calls, api } = setup({ current: { ...snapshot, bodyHTML: suspicious }, missing: true });
  assert.equal(await moderate({ ...event, issue: { number: 42, pull_request: {} } }, api), 'review');
  assert.deepEqual(calls.map(c => c.path), ['/graphql', '/graphql', '/labels/needs-moderation', '/labels', '/issues/42/labels']);
  assert.deepEqual(calls.at(-1).body, { labels: ['needs-moderation'] });
});

test('missing permission or rejected mutation falls back to the human queue', async () => {
  for (const reject of [true, false]) {
    const { calls, api } = setup({ current: { ...snapshot, viewerCanMinimize: reject }, reject });
    assert.match(await moderate(event, api), /^review/);
    assert.deepEqual(calls.at(-1), { path: '/issues/42/labels', body: { labels: ['needs-moderation'] } });
  }
});


for (const action of ['created', 'edited']) {
  test(action + ' borderline comments are only labeled, never auto-hidden', async () => {
    for (const bodyHTML of cases.review) {
      const { calls, api } = setup({ current: { ...snapshot, bodyHTML } });
      assert.equal(await moderate({ ...event, action }, api), 'review');
      assert.deepEqual(calls.map(c => c.path), ['/graphql', '/graphql', '/labels/needs-moderation', '/issues/42/labels']);
      assert.ok(calls.slice(0, 2).every(c => c.body.query.startsWith('query')));
    }
  });
}

test('do not queue a stale review after a user fixes their post', async () => {
  const { calls, api } = setup({
    current: { ...snapshot, bodyHTML: suspicious },
    latest: { ...snapshot, body: 'fixed', bodyHTML: 'fixed', updatedAt: 'B' }
  });
  assert.equal(await moderate(event, api), 'skipped');
  assert.equal(calls.length, 2);
});
