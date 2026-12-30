const marker = '<!-- the-developer-pr-review-guide -->';

function reviewFrom(action, comments, pull) {
  if (action === 'opened' || action === 'labeled') return '';
  const previous = comments.find(c => c.user?.login === 'github-actions[bot]' && c.body?.startsWith(marker));
  if (!previous) return '';
  const line = previous.body.split('\n').find(s => s.startsWith('기준 커밋 ['))?.replace(/ · 기준 시각 [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2} KST$/, '');
  const sha = line?.match(/\/commits\/([a-f0-9]{40})\)$/)?.[1];
  if (!sha || !line.endsWith('(' + pull.html_url + '/commits/' + sha + ')')) {
    throw new Error('Missing previous review SHA. Request a full review with the full-review label.');
  }
  return sha;
}

async function reviewFiles(github, repo, files, from, head) {
  const visible = files.filter(file => !/^Docs\/(?:99_)?archive\//.test(file.filename));
  if (!from) return visible;
  if (from === head) return [];
  const { data } = await github.rest.repos.compareCommitsWithBasehead({ ...repo, basehead: from + '...' + head });
  if (data.status !== 'ahead' || data.merge_base_commit?.sha !== from || !Array.isArray(data.files)) {
    throw new Error('Incomplete or divergent review comparison. Request a full review with the full-review label.');
  }
  if (data.files.length >= 300) return null;
  const paths = new Set(visible.map(file => file.filename));
  return data.files.filter(file => paths.has(file.filename));
}

function rightLine(patch, target, includeContext = false) {
  let line = 0;
  for (const row of patch.split('\n')) {
    const hunk = /^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(row);
    if (hunk) line = Number(hunk[1]);
    else if (line > 0 && (row.startsWith('+') || row.startsWith(' '))) {
      if (line === target && (includeContext || row.startsWith('+'))) return row.slice(1);
      line++;
    }
  }
}

// An inline comment needs a new line in both the push and the cumulative local diff.
function findingAnchor(files, scoped) {
  const patches = list => new Map(list.map(file => [file.filename, file.patch ?? '']));
  const full = patches(files);
  const delta = patches(scoped);
  return (path, line) => {
    const code = rightLine(delta.get(path) ?? '', line);
    if (code !== undefined && code === rightLine(full.get(path) ?? '', line)) return code;
  };
}


function githubReviewAnchor(files) {
  const patches = new Map(files.map(file => [file.filename, file.patch ?? '']));
  return (path, line) => rightLine(patches.get(path) ?? '', line, true);
}

async function readPatch(args) {
  const { spawn } = require('node:child_process');
  const { once } = require('node:events');
  const child = spawn('git', args, { stdio: ['ignore', 'pipe', 'inherit'] });
  const closed = once(child, 'close');
  let patch = '';
  let pending = '';
  let skipping = false;
  // Unity 폰트 아틀라스처럼 긴 줄은 diff 접두사만 남겨 이후 줄 번호를 유지한다.
  child.stdout.setEncoding('utf8');
  child.stdout.on('data', chunk => {
    if (patch.length >= 160001) return;
    const lines = chunk.split('\n');
    for (let i = 0; i < lines.length; i++) {
      if (!skipping) {
        pending += lines[i];
        if (pending.length > 16384) {
          pending = pending.slice(0, 1) + '[oversized line omitted]';
          skipping = true;
        }
      }
      if (i === lines.length - 1) break;
      patch += pending + '\n';
      pending = '';
      skipping = false;
      if (patch.length >= 160001) break;
    }
  });
  const [status, signal] = await closed;
  if (status !== 0) throw new Error('git diff failed: ' + (signal || status));
  return patch + pending;
}

async function gitReviewScope(base, head, from) {
  const { execFileSync } = require('node:child_process');
  const git = (...args) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 32 * 1024 * 1024 });
  for (const sha of [base, head, ...(from ? [from] : [])]) {
    if (!/^[a-f0-9]{40}$/.test(sha)) throw new Error('Invalid review commit SHA.');
  }
  const auth = Buffer.from('x-access-token:' + process.env.REVIEW_GIT_TOKEN).toString('base64');
  execFileSync('git', ['--config-env=http.extraheader=REVIEW_GIT_AUTH', 'fetch', '--no-tags',
    '--no-recurse-submodules', 'origin', head, ...(from ? [from] : [])], {
    env: { ...process.env, REVIEW_GIT_AUTH: 'AUTHORIZATION: basic ' + auth }, stdio: 'ignore'
  });
  const start = git('merge-base', base, head).trim();
  if (from && git('merge-base', from, head).trim() !== from) {
    throw new Error('Divergent review comparison. Request a full review with the full-review label.');
  }
  const list = async source => {
    const paths = git('diff', '--name-status', '-z', '--no-renames', source, head, '--',
      ':(exclude,glob,icase)**/*.unity', ':(exclude)Docs/archive', ':(exclude)Docs/99_archive').split('\0');
    const files = [];
    for (let i = 0; i + 1 < paths.length; i += 2) {
      const [status, filename] = paths.slice(i, i + 2);
      let patch = '';
      if (status !== 'D' && !filename.endsWith('.meta')) {
        patch = await readPatch(['--literal-pathspecs', 'diff', '--no-ext-diff', '--no-textconv', '--no-renames',
          '--unified=3', source, head, '--', filename]);
      }
      files.push({ status, filename, patch });
    }
    return files;
  };
  const full = await list(start);
  const paths = new Set(full.map(file => file.filename));
  return { full, scoped: from ? (await list(from)).filter(file => paths.has(file.filename)) : full };
}

module.exports = { reviewFrom, reviewFiles, findingAnchor, githubReviewAnchor, gitReviewScope };
