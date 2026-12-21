const assert = require('node:assert/strict');
const test = require('node:test');
const { collectCandidates, resolveVerifiedFindings } = require('./pr-review-resolve.cjs');

const original = 'a'.repeat(40);
const head = 'b'.repeat(40);
const path = 'Assets/Scripts/Example.cs';
const commentId = 3_000_000_001;
const marker = '<!-- the-developer-finding:' + '4'.repeat(64) + ':' + '5'.repeat(64) + ' -->\n';
const fix = { commentId, line: 1, code: 'if (target == null) return;', reason: 'Guards the null dereference.' };

function setup(options = {}) {
  const pull = { number: 791, state: 'open', draft: false,
    head: { sha: head, repo: { id: 1 } }, base: { sha: 'base', ref: 'main' } };
  const context = { repo: { owner: 'team', repo: 'game' },
    payload: { action: 'synchronize', pull_request: pull, repository: { id: 1 } } };
  const comment = { id: commentId, node_id: 'comment', path, body: marker + 'Null target crashes.',
    user: { login: 'github-actions[bot]' }, original_commit_id: original, ...options.comment };
  const thread = { id: 'thread', path, isResolved: false, viewerCanResolve: false,
    comments: { nodes: [{ id: 'comment' }] }, ...options.thread };
  const before = options.before ?? 'target.Fire();';
  const after = options.after ?? fix.code + '\ntarget.Fire();';
  const mutations = [];
  let pullReads = 0;
  const github = {
    paginate: async () => [comment],
    rest: {
      pulls: {
        listReviewComments() {},
        get: async () => ({ data: ++pullReads > 1 && options.stale
          ? { ...pull, head: { ...pull.head, sha: 'new' } } : pull }),
      },
      repos: {
        compareCommitsWithBasehead: async () => ({ data: {
          status: 'ahead', merge_base_commit: { sha: original },
          files: [{ filename: path, status: 'modified', additions: 1, deletions: 0,
            patch: '@@ -1 +1,2 @@\n+' + after.split('\n')[0] + '\n target.Fire();', ...options.file }],
        } }),
        getContent: async ({ ref }) => {
          const bytes = Buffer.from(ref === original ? before : after);
          return { data: { type: 'file', encoding: 'base64', path, size: bytes.length,
            content: bytes.toString('base64') } };
        },
      },
    },
    graphql: async (query, { id }) => {
      if (query.startsWith('query ReviewThreads')) return { repository: { pullRequest: {
        reviewThreads: { nodes: [thread], pageInfo: { hasNextPage: false } },
      } } };
      if (query.startsWith('query ReviewThreadForResolution')) return { node: thread };
      mutations.push(id);
      if (options.mutationError) throw options.mutationError;
      return { resolveReviewThread: { thread: { id, isResolved: true } } };
    },
  };
  const core = { info() {}, warning() {} };
  return { mutations, candidates: () => collectCandidates(github, context),
    resolve: (fixes = [fix]) => resolveVerifiedFindings(github, context, core, { fixes }) };
}

test('resolves a verified fix on an older bot finding', async () => {
  const run = setup();
  await run.resolve();
  assert.deepEqual(run.mutations, ['thread']);
});

test('excludes human threads, replies and unrelated bot messages', async () => {
  for (const comment of [
    { user: { login: 'someone' } },
    { in_reply_to_id: 123 },
    { body: 'Bot reply without a finding marker.' },
  ]) {
    const run = setup({ comment });
    assert.deepEqual(await run.candidates(), []);
    await run.resolve();
    assert.deepEqual(run.mutations, []);
  }
});

test('keeps uncertain findings and unmatched evidence open', async () => {
  for (const fixes of [[], [{ ...fix, line: 2 }], [{ ...fix, code: 'made up' }], [fix, fix]]) {
    const run = setup();
    await run.resolve(fixes);
    assert.deepEqual(run.mutations, []);
  }
});

test('does not resolve using whitespace-only or comment-only changes', async () => {
  const whitespace = setup({ before: 'if(target==null) return;\ntarget.Fire();' });
  await whitespace.resolve();
  assert.deepEqual(whitespace.mutations, []);
  const code = '// if (target == null) return;';
  const comment = setup({ after: code + '\ntarget.Fire();' });
  await comment.resolve([{ ...fix, code }]);
  assert.deepEqual(comment.mutations, []);
});

test('leaves missing or incomplete code evidence open', async () => {
  for (const file of [{ status: 'renamed' }, { additions: 4 }, { patch: undefined }]) {
    const run = setup({ file });
    await run.resolve();
    assert.deepEqual(run.mutations, []);
  }
});

test('skips an already resolved thread', async () => {
  const run = setup({ thread: { isResolved: true } });
  await run.resolve();
  assert.deepEqual(run.mutations, []);
});

test('reports a GitHub mutation rejection instead of silently skipping', async () => {
  const run = setup({ mutationError: new Error('Resource not accessible by integration') });
  await assert.rejects(run.resolve(), /Resource not accessible by integration/);
  assert.deepEqual(run.mutations, ['thread']);
});

test('checks the current PR head again before the mutation', async () => {
  const run = setup({ stale: true });
  await run.resolve();
  assert.deepEqual(run.mutations, []);
});

const deletion = {
  comment: { side: 'RIGHT', original_line: 2, body: marker + 'Remove obsolete overload.' },
  before: 'class A {\nvoid Buy(bool cleared) => Buy(cleared ? 2 : 1);\nvoid Buy(int stage) {}\n}',
  after: 'class A {\nvoid Buy(int stage) {}\n}',
  file: { additions: 0, deletions: 1,
    patch: '@@ -1,4 +1,3 @@\n class A {\n-void Buy(bool cleared) => Buy(cleared ? 2 : 1);\n void Buy(int stage) {}\n }' },
};
const removed = { commentId, line: 2, code: 'void Buy(bool cleared) => Buy(cleared ? 2 : 1);',
  reason: 'The obsolete overload is gone and only the stage number API remains.' };

test('accepts a confirmed deletion of the original bot anchor', async () => {
  const run = setup(deletion);
  assert.equal((await run.candidates()).length, 1);
  await run.resolve([removed]);
  assert.deepEqual(run.mutations, ['thread']);
});

test('deletion alone is insufficient without the exact original anchor and a decision', async () => {
  for (const options of [
    { comment: { original_line: 3 } }, { comment: { side: 'LEFT' } },
    { comment: { user: { login: 'human' } } }, { stale: true },
    { file: { deletions: 2 } }, { file: { status: 'removed' } }, { after: 'different source' },
    { before: deletion.before + '\n' + removed.code, after: deletion.after + '\n' + removed.code.replaceAll(' ', '') },
  ]) {
    const run = setup({ ...deletion, ...options, comment: { ...deletion.comment, ...options.comment },
      file: { ...deletion.file, ...options.file } });
    await run.resolve([removed]);
    assert.deepEqual(run.mutations, []);
  }
  for (const results of [[], [removed, removed], [{ ...removed, reason: '' }], [{ ...removed, code: 'wrong' }]]) {
    const run = setup(deletion);
    await run.resolve(results);
    assert.deepEqual(run.mutations, []);
  }
});

test('includes large turret sources but still bounds file size', async () => {
  const source = 'x'.repeat(49522);
  assert.equal((await setup({before: source, after: fix.code + '\n' + source}).candidates()).length, 1);
  assert.equal((await setup({before: 'x'.repeat(64001)}).candidates()).length, 0);
});
