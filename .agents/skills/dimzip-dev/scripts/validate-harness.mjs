import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const root = process.cwd();
const skills = ['dimzip-dev', 'dimzip-wpf', 'dimzip-archive-safety', 'dimzip-qa'];
let checked = 0;
function walk(dir) {
  return fs.readdirSync(dir, {withFileTypes: true}).flatMap(entry => {
    const file = path.join(dir, entry.name);
    return entry.isDirectory() ? walk(file) : [file];
  });
}
for (const skill of skills) {
  const codex = path.join(root, '.agents', 'skills', skill);
  const claude = path.join(root, '.claude', 'skills', skill);
  const left = walk(codex).map(file => path.relative(codex, file)).sort();
  const right = walk(claude).map(file => path.relative(claude, file)).sort();
  assert.deepEqual(left, right, `${skill}: runtime file list differs`);
  for (const file of left) {
    assert.ok(fs.readFileSync(path.join(codex, file)).equals(fs.readFileSync(path.join(claude, file))), `${skill}/${file}: runtime contents differ`);
    checked++;
  }
  const source = fs.readFileSync(path.join(codex, 'SKILL.md'), 'utf8');
  const front = source.match(/^---\r?\n([\s\S]*?)\r?\n---/);
  assert.ok(front, `${skill}: missing frontmatter`);
  assert.equal(front[1].match(/^name: (.+)$/m)?.[1], skill);
  const description = front[1].match(/^description: (.+)$/m)?.[1];
  assert.ok(description && description.length <= 1024 && !/[<>]/.test(description), `${skill}: invalid description`);
  assert.ok(/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(skill) && skill.length < 64);
  assert.ok(source.split('\n').length <= 500, `${skill}: body too long`);
  assert.ok(!/^\s*\[TODO:/m.test(source), `${skill}: unfinished scaffold`);
}
for (const name of ['dimzip-builder', 'dimzip-reviewer']) {
  assert.ok(fs.existsSync(path.join(root, '.claude', 'agents', `${name}.md`)));
  assert.ok(fs.existsSync(path.join(root, '.codex', 'agents', `${name}.toml`)));
}
for (const file of walk(path.join(root, 'docs')).filter(file => file.endsWith('.md'))) {
  const text = fs.readFileSync(file, 'utf8')
    .replace(/^[ \t]*\x60{3}[^\n]*\n[\s\S]*?^[ \t]*\x60{3}[^\n]*$/gm, '')
    .replace(/\x60[^\x60\n]*\x60/g, '');
  for (const match of text.matchAll(/\[[^\]]+\]\(([^)]+)\)/g)) {
    const target = match[1];
    if (/^(?:https?:|#)/.test(target)) continue;
    assert.ok(fs.existsSync(path.resolve(path.dirname(file), target.split('#')[0])), `${file}: missing link ${target}`);
  }
}
console.log(`HARNESS: ok (${skills.length} skills, ${checked} mirrored files, role definitions, docs links)`);
