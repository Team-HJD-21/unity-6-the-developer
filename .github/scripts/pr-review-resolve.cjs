const marker = /^<!-- the-developer-finding:[a-f0-9]{64}:[a-f0-9]{64} -->\r?\n/;
const fields = 'id isResolved path comments(first: 1) { nodes { id } }';

async function currentPull(github, { payload, repo }) {
  const event = payload.pull_request;
  if (payload.action !== 'synchronize' || event?.base.ref !== 'main') return;
  const { data: pull } = await github.rest.pulls.get({ ...repo, pull_number: event.number });
  if (pull.state === 'open' && !pull.draft && pull.head.repo?.id === payload.repository.id
      && pull.head.sha === event.head.sha && pull.base.sha === event.base.sha) return pull;
}

async function openThreads(github, context) {
  const threads = [];
  let cursor = null;
  do {
    const { repository } = await github.graphql(
      'query ReviewThreads($owner: String!, $repo: String!, $number: Int!, $cursor: String) {'
      + ' repository(owner: $owner, name: $repo) { pullRequest(number: $number) {'
      + ' reviewThreads(first: 50, after: $cursor) { nodes { ' + fields
      + ' } pageInfo { hasNextPage endCursor } } } } }',
      { ...context.repo, number: context.payload.pull_request.number, cursor });
    const page = repository.pullRequest.reviewThreads;
    threads.push(...page.nodes.filter(thread => thread?.isResolved === false));
    cursor = page.pageInfo.hasNextPage ? page.pageInfo.endCursor : null;
  } while (cursor);
  return threads;
}

async function readSource(github, repo, ref, path) {
  const { data } = await github.rest.repos.getContent({ ...repo, ref, path });
  if (data.type !== 'file' || data.path !== path || data.encoding !== 'base64'
      || !Number.isSafeInteger(data.size) || data.size > 24_000) return;
  const bytes = Buffer.from(data.content, 'base64');
  if (bytes.length !== data.size || bytes.includes(0)) return;
  const decoder = new TextDecoder('utf-8', { fatal: true });
  try {
    return decoder.decode(bytes).replace(/\r\n/g, '\n');
  } catch (error) {
    if (!(error instanceof TypeError)) throw error;
  }
}

async function optionalEvidence(request) {
  try {
    return await request();
  } catch (error) {
    if (![404, 409, 422].includes(error.status)) throw error;
  }
}

function addedLines(patch, expectedAdditions, expectedDeletions) {
  const added = new Map();
  let removed = 0;
  let line = 0;
  for (const row of patch.split('\n')) {
    const hunk = /^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(row);
    if (hunk) line = Number(hunk[1]);
    else if (row.startsWith('+') && line > 0) added.set(line++, row.slice(1).trim());
    else if (row.startsWith('-')) removed++;
    else if (row.startsWith(' ')) line++;
  }
  if (added.size === expectedAdditions && removed === expectedDeletions) return added;
}

async function collectCandidates(github, context) {
  const pull = await currentPull(github, context);
  if (!pull) return [];
  const [threads, comments] = await Promise.all([
    openThreads(github, context),
    github.paginate(github.rest.pulls.listReviewComments, {
      ...context.repo, pull_number: pull.number, per_page: 100,
    }),
  ]);
  const botComments = new Map(comments
    .filter(comment => !comment.in_reply_to_id && comment.user?.login === 'github-actions[bot]' && marker.test(comment.body))
    .map(comment => [comment.node_id, comment]));
  const comparisons = new Map();
  const candidates = [];
  let inputSize = 0;
  for (const thread of threads) {
    if (candidates.length === 6) break;
    const root = thread.comments.nodes[0];
    const comment = botComments.get(root?.id);
    if (!comment || thread.path !== comment.path) continue;
    const originalSha = comment.original_commit_id;
    const sha = pull.head.sha;
    if (!/^[a-f0-9]{40}$/.test(originalSha) || originalSha === sha) continue;
    if (!comparisons.has(originalSha)) {
      const comparison = await optionalEvidence(async () => (await github.rest.repos.compareCommitsWithBasehead({
        ...context.repo, basehead: originalSha + '...' + sha,
      })).data);
      comparisons.set(originalSha, comparison?.status === 'ahead'
        && comparison.merge_base_commit?.sha === originalSha ? comparison.files : null);
    }
    const file = comparisons.get(originalSha)?.find(file => file.filename === thread.path);
    if (file?.status !== 'modified' || !file.patch || file.patch.length > 12_000
        || !addedLines(file.patch, file.additions, file.deletions)?.size) continue;

    const [before, after] = await Promise.all([originalSha, sha].map(ref =>
      optionalEvidence(() => readSource(github, context.repo, ref, thread.path))));
    if (before === undefined || after === undefined) continue;
    const candidate = {
      threadId: thread.id,
      commentId: comment.id,
      commentNodeId: comment.node_id,
      path: thread.path,
      originalLine: comment.original_line,
      finding: comment.body.replace(marker, ''),
      originalHunk: comment.diff_hunk,
      patch: file.patch,
      additions: file.additions,
      deletions: file.deletions,
      before,
      after,
    };
    const length = JSON.stringify(candidate).length;
    if (inputSize + length > 120_000) continue;
    inputSize += length;
    candidates.push(candidate);
  }
  return candidates;
}

function hasChangedCode(candidate, fix) {
  if (!Number.isSafeInteger(fix.line) || fix.line < 1 || typeof fix.code !== 'string'
      || typeof fix.reason !== 'string' || !fix.reason.trim()) return false;
  const code = fix.code.trim();
  if (!/\w/.test(code) || /^(\/\/|\/\*|\*|#|<!--)/.test(code)) return false;
  const added = addedLines(candidate.patch, candidate.additions, candidate.deletions);
  const normalized = code.replace(/\s+/g, '');
  return added?.get(fix.line) === code && candidate.after.split('\n')[fix.line - 1]?.trim() === code
    && !candidate.before.split('\n').some(line => line.replace(/\s+/g, '') === normalized);
}

async function resolveVerifiedFindings(github, context, core, decisions) {
  if (!Array.isArray(decisions?.fixes)) throw new Error('Invalid recheck output');
  if (!decisions.fixes.length) return;
  const candidates = await collectCandidates(github, context);
  for (const candidate of candidates) {
    const fixes = decisions.fixes.filter(fix => fix?.commentId === candidate.commentId);
    if (fixes.length !== 1 || !hasChangedCode(candidate, fixes[0])) continue;
    const { node: thread } = await github.graphql(
      'query ReviewThreadForResolution($id: ID!) { node(id: $id) { ... on PullRequestReviewThread { '
      + fields + ' viewerCanResolve } } }', { id: candidate.threadId });
    if (thread?.isResolved !== false || thread.comments.nodes[0]?.id !== candidate.commentNodeId) continue;
    if (!thread.viewerCanResolve) {
      core.warning('GitHub denied permission to resolve bot comment ' + candidate.commentId);
      continue;
    }
    if (!await currentPull(github, context)) return;
    const { resolveReviewThread } = await github.graphql(
      'mutation ResolveVerifiedReviewThread($id: ID!) {'
      + ' resolveReviewThread(input: {threadId: $id}) { thread { id isResolved } } }',
      { id: candidate.threadId });
    if (resolveReviewThread?.thread?.id !== candidate.threadId || !resolveReviewThread.thread.isResolved) {
      throw new Error('GitHub did not confirm thread resolution');
    }
    core.info('Resolved bot comment ' + candidate.commentId);
  }
}

module.exports = { collectCandidates, resolveVerifiedFindings };
