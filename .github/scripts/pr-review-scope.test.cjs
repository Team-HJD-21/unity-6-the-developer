const test = require('node:test');
const assert = require('node:assert/strict');
const { reviewFrom, reviewFiles, findingAnchor, githubReviewAnchor } = require('./pr-review-scope.cjs');

const from = 'a'.repeat(40);
const head = 'b'.repeat(40);
const pull = { html_url: 'https://github.com/team/game/pull/790' };
const guide = { user: { login: 'github-actions[bot]' },
  body: '<!-- the-developer-pr-review-guide -->\n기준 커밋 [' + from.slice(0, 7) + '](' + pull.html_url + '/commits/' + from + ')' };
const files = [
  { filename: 'A.cs', patch: '@@ -0,0 +1,3 @@\n+old\n+new\n+other' },
  { filename: 'B.cs', patch: '@@ -0,0 +1 @@\n+unrelated' },
  { filename: 'Docs/99_archive/C.md' },
];
const delta = { filename: 'A.cs', patch: '@@ -1,2 +1,3 @@\n old\n+new\n other' };
function api(overrides = {}) {
  return { rest: { repos: { compareCommitsWithBasehead: async ({ basehead }) => {
    assert.equal(basehead, from + '...' + head);
    return { data: { status: 'ahead', merge_base_commit: { sha: from },
      files: [delta, files[2], { filename: 'main-only.cs' }], ...overrides } };
  } } } };
}

test('first review and explicit full review cover all visible PR changes', async () => {
  assert.equal(reviewFrom('opened', [], pull), '');
  assert.equal(reviewFrom('ready_for_review', [], pull), '');
  assert.equal(reviewFrom('labeled', [guide], pull), '');
  assert.deepEqual(await reviewFiles({}, {}, files, '', head), files.slice(0, 2));
});

test('only a previous bot guide for this PR establishes the baseline', () => {
  const fake = { ...guide, user: { login: 'someone' } };
  assert.equal(reviewFrom('synchronize', [fake, guide], pull), from);
  assert.equal(reviewFrom('reopened', [guide], pull), from);
  assert.throws(() => reviewFrom('synchronize', [guide], { html_url: 'other' }));
});

test('push excludes archive, main-only files, old lines and unchanged files', async () => {
  const scoped = await reviewFiles(api(), {}, files, from, head);
  assert.deepEqual(scoped, [delta]);
  const anchor = findingAnchor(files, scoped);
  assert.equal(anchor('A.cs', 2), 'new');
  assert.equal(anchor('A.cs', 1), undefined);
  assert.equal(anchor('B.cs', 1), undefined);
  assert.equal(findingAnchor(files, [{ ...delta, patch: '@@ -0,0 +2 @@\n+mismatch' }])('A.cs', 2), undefined);
});

test('same head is skipped and a divergent compare still requires explicit full review', async () => {
  assert.deepEqual(await reviewFiles({}, {}, files, head, head), []);
  for (const data of [{ status: 'diverged' }, { merge_base_commit: { sha: 'other' } }]) {
    await assert.rejects(reviewFiles(api(data), {}, files, from, head), /full-review/);
  }
});

test('the compare limit signals that a full PR review is needed', async () => {
  const capped = api({ files: Array(300).fill(delta) });
  assert.equal(await reviewFiles(capped, {}, files, from, head), null);
  const belowCap = api({ files: Array(299).fill(delta) });
  assert.equal((await reviewFiles(belowCap, {}, files, from, head)).length, 299);
});

test('reads the same review baseline with the KST timestamp', () => {
  const body = guide.body + ' · 기준 시각 2026-12-22 01:23:19 KST';
  assert.equal(reviewFrom('synchronize', [{ ...guide, body }], pull), from);
});

test('GitHub rename patches only anchor lines present on the right side of the displayed diff', () => {
  const path = 'WaterSurfaceWaves.shader';
  const local = [{ filename: path, patch: '@@ -0,0 +190,2 @@\n+unchanged on rename\n+changed' }];
  const localAnchor = findingAnchor(local, local);
  const remoteAnchor = githubReviewAnchor([
    { filename: path, previous_filename: 'Stage1ShoreWaves.shader', status: 'renamed',
      patch: '@@ -186,2 +191,2 @@\n-old\n+changed\n context' },
    { filename: 'binary.asset', status: 'modified' },
  ]);
  assert.equal(localAnchor(path, 190), 'unchanged on rename');
  assert.equal(remoteAnchor(path, 190), undefined);
  assert.equal(remoteAnchor(path, 191), localAnchor(path, 191));
  assert.equal(remoteAnchor(path, 192), 'context');
  assert.equal(remoteAnchor('Stage1ShoreWaves.shader', 191), undefined);
  assert.equal(remoteAnchor('binary.asset', 1), undefined);
});
