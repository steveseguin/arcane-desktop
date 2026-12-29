'use strict';

const assert = require('node:assert/strict');
const { readLog, compare } = require('../tools/voice-score.cjs');

const phrases = ['Stop talking.', 'Stop listening.', 'Pause.', "How's it going?", 'What needs my attention?',
  'List projects.', 'Switch to Orchard.', 'Wait, I have a different question.',
  'No, I meant next Friday morning.', 'Please stop talking.', 'Please pause.',
  'Please list projects.', 'Please switch to orchard.'];

function log(failures = []) {
  const lines = ['Synthetic replay SHA256 ' + 'A'.repeat(64)];
  for (let i = 0; i < 6; i++) lines.push('PASS render ' + i + ' alone never starts a message');
  const totals = [0, 0, 0, 0];
  const summary = (k, [c, r, m, w]) => k + ' correct=' + c + ' repeat=' + r + ' missed=' + m + ' wrong=' + w;
  for (const pack of ['xasr', 'nemotron', 'nemotron35']) {
    for (const [j, phrase] of phrases.entries()) {
      const counts = [6, 0, 0, 0];
      for (const [model, index, id, result = 'held'] of failures) {
        if (pack !== model || j !== index) continue;
        counts[0]--;
        counts[['ok', 'held', 'missed', 'wrong route'].indexOf(result)]++;
        lines.push(pack + ' render ' + id + ' ' + result + ' ' + phrase + ' -> synthetic detail');
      }
      lines.push(summary(pack + ' ' + phrase, counts));
      counts.forEach((n, i) => { totals[i] += n; });
    }
  }
  lines.push(summary('Total', totals));
  if (!totals[2] && !totals[3]) lines.push('PASS no incorrect routes or missed interruptions in the fixed mix');
  return lines.join('\r\n');
}

const read = text => readLog(Buffer.from(text));
const perfect = read(log());
const held = [['xasr', 2, 0], ['nemotron', 6, 4]];
const before = readLog(Buffer.from('\uFEFF' + log(held), 'utf16le'));
assert.equal(compare(before, perfect).passed, true);
assert.match(compare(before, perfect).text, /Recovered 2   Lost 0/);
assert(!compare(before, perfect).text.includes('synthetic detail'));

// Replacing one lost pause with another fails even if both the total
// and every individual model improve or hold steady.
const swapped = compare(before, read(log([['xasr', 2, 1]])));
assert(!swapped.passed && swapped.text.includes('Lost a previously recognized stop or pause'));
for (const fault of ['missed', 'wrong route']) {
  assert(!compare(before, read(log([['xasr', 6, 1, fault]]))).passed);
}
assert(!compare(before, read(log([['nemotron35', 5, 2]]))).passed);
const repeats = Array.from({ length: 24 }, (_, i) => ['xasr', 5 + Math.floor(i / 6), i % 6]);
assert(!compare(read(log(repeats)), read(log(repeats))).passed);
assert(compare(read(log(repeats)), read(log(repeats.slice(1)))).passed);

assert.throws(() => compare(perfect, read(log().replace('A'.repeat(64), 'B'.repeat(64)))), /Different audio/);
for (const bad of [
  log() + '\r\n' + log(), log().split('Total')[0], log().split('PASS no incorrect')[0],
  log().replace('PASS render 2', 'missing control'), log().replace('Total correct=234', 'Total correct=233'),
  log().replace('xasr Pause.', 'xasr List projects.'), log().replaceAll('nemotron35', 'other'),
  log(held).replace('render 0 held', 'render 6 held'), log(held).replace('held Pause.', 'held List projects.'),
  log([['xasr', 1, 0], ['xasr', 1, 0]])
]) assert.throws(() => read(bad));

console.log('PASS matched interruption scores, render-level regressions and invalid logs');

function negativeLog(change = 'held') {
  const lines = ['Synthetic replay SHA256 ' + 'A'.repeat(64)];
  for (let i = 0; i < 3; i++) lines.push('PASS render ' + i + ' alone never starts a message');
  const counts = { chat: 0, held: 0, missed: 0, 'wrong route': 0 };
  const clips = ['Do not stop listening.', "Don't pause.", 'You said list projects.', 'Keep talking.',
    "No, it's a pause.", 'Please keep going.', 'The last project.', 'Which one?',
    'They said stop talking.', 'Please continue.'];
  for (const model of ['xasr', 'nemotron', 'nemotron35']) {
    for (const clip of clips) for (let id = 0; id < 3; id++) {
      const outcome = model === 'xasr' && clip === "Don't pause." && id === 1 ? change : id === 2 ? 'chat' : 'held';
      counts[outcome]++;
      lines.push(model + ' render ' + id + ' ' + outcome + ' ' + clip + ' -> synthetic detail');
    }
  }
  lines.push('Distractors packs=3 chat=' + counts.chat + ' repeat=' + counts.held +
    ' missed=' + counts.missed + ' false_controls=' + counts['wrong route']);
  if (!counts.missed && !counts['wrong route'])
    lines.push('PASS no distractor becomes a local control and all interruptions detected');
  return lines.join('\r\n');
}
const good = read(negativeLog());
const unsafe = readLog(Buffer.from('\uFEFF' + negativeLog('wrong route'), 'utf16le'));
const fix = compare(unsafe, good);
assert(fix.passed && fix.text.includes("Don't pause.  wrong route -> held"));
assert(!fix.text.includes('synthetic detail'));
assert(!compare(good, unsafe).passed && compare(good, unsafe).text.includes('False controls'));
assert(!compare(unsafe, unsafe).passed);
assert(!compare(good, read(negativeLog('missed'))).passed);
assert.throws(() => compare(good, perfect), /Different replay types/);
assert.throws(() => compare(good, read(negativeLog().replace('A'.repeat(64), 'B'.repeat(64)))), /Different audio/);
for (const invalid of [
  negativeLog().split('PASS no distractor')[0], negativeLog().replace('packs=3', 'packs=2'),
  negativeLog().replace('chat=30', 'chat=31'), negativeLog().replace('xasr render 0', 'xasr render 1'),
  negativeLog().replace('render 0 held', 'render 3 held'), negativeLog().replace('xasr render 1', 'other render 1'),
  negativeLog().replace('held Do not stop listening.', 'held Stop listening.'),
  negativeLog().replace(/^xasr render 1 held.*$/m, '')
]) assert.throws(() => read(invalid));
console.log('PASS matched non-command controls, false activations, misses and incomplete runs');
