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

function addedLine(patch, target) {
  let line = 0;
  for (const row of patch.split('\n')) {
    const hunk = /^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(row);
    if (hunk) line = Number(hunk[1]);
    else if (line > 0 && row.startsWith('+')) {
      if (line === target) return row.slice(1);
      line++;
    } else if (line > 0 && row.startsWith(' ')) line++;
  }
}

// An inline comment needs a new line in both the push and GitHub's cumulative PR diff.
function findingAnchor(files, scoped) {
  const patches = list => new Map(list.map(file => [file.filename, file.patch ?? '']));
  const full = patches(files);
  const delta = patches(scoped);
  return (path, line) => {
    const code = addedLine(delta.get(path) ?? '', line);
    if (code !== undefined && code === addedLine(full.get(path) ?? '', line)) return code;
  };
}

module.exports = { reviewFrom, reviewFiles, findingAnchor };
