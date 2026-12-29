#!/usr/bin/env node
// Compare two complete --echo-replay logs. Discard the actual transcript.
// Command logs imply successes by subtraction. Distractor logs list every case.
'use strict';

const fs = require('node:fs');
const assert = require('node:assert/strict');

const packs = ['xasr', 'nemotron', 'nemotron35'];
const commands = [
  'Stop talking.', 'Stop listening.', 'Pause.', "How's it going?",
  'What needs my attention?', 'List projects.', 'Switch to Orchard.',
  'Wait, I have a different question.', 'No, I meant next Friday morning.',
  'Please stop talking.', 'Please pause.', 'Please list projects.', 'Please switch to orchard.'
];
const protectedCommands = new Set([
  'Stop talking.', 'Stop listening.', 'Please stop talking.', 'Pause.', 'Please pause.'
]);
const distractors = [
  'Do not stop listening.', "Don't pause.", 'You said list projects.', 'Keep talking.',
  "No, it's a pause.", 'Please keep going.', 'The last project.', 'Which one?',
  'They said stop talking.', 'Please continue.'
];
const commandRenders = 6;
const total = packs.length * commands.length * commandRenders;
const target = Math.ceil(total * 0.9);

function readLog(bytes) {
  // Windows PowerShell redirects native output as UTF-16LE.
  const encoding = bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8';
  const lines = bytes.toString(encoding).replace(/^\uFEFF/, '').split(/\r?\n/);
  const negative = lines.some(line => line.startsWith('Distractors packs='));
  const phrases = negative ? distractors : commands;
  const renders = negative ? 3 : commandRenders;
  const statuses = [negative ? 'chat' : 'ok', 'held', 'missed', 'wrong route'];
  const success = negative ? 'PASS no distractor becomes a local control and all interruptions detected' :
    'PASS no incorrect routes or missed interruptions in the fixed mix';
  const summaries = new Map();
  const events = new Map();
  const alone = new Set();
  let digest, totals, passed = false;
  for (const line of lines) {
    let match;
    if ((match = /^Synthetic replay SHA256 ([0-9a-f]{64})$/i.exec(line))) {
      assert(!digest, 'Multiple runs in one log');
      digest = match[1].toUpperCase();
    } else if ((match = /^PASS render (\d+) alone never starts a message$/.exec(line))) {
      const n = Number(match[1]);
      assert(n < renders && !alone.has(n), 'Invalid playback control');
      alone.add(n);
    } else if ((match = /^(\w+) render (\d+) (chat|held|wrong route|missed) (.+?) -> /.exec(line))) {
      const [, pack, id, status, phrase] = match;
      assert(packs.includes(pack) && phrases.includes(phrase) && Number(id) < renders &&
        statuses.includes(status), 'Unknown replay row');
      const key = pack + ' ' + phrase;
      if (!events.has(key)) events.set(key, new Map());
      const rows = events.get(key);
      assert(!rows.has(Number(id)), 'Duplicate result for ' + key);
      rows.set(Number(id), status);
    } else if ((match = /^Distractors packs=(\d+) chat=(\d+) repeat=(\d+) missed=(\d+) false_controls=(\d+)$/.exec(line))) {
      assert(!totals && Number(match[1]) === packs.length, 'Expected one distractor summary for all three recognizers');
      totals = match.slice(2).map(Number);
    } else if ((match = /^(.+) correct=(\d+) repeat=(\d+) missed=(\d+) wrong=(\d+)$/.exec(line))) {
      assert(!negative, 'Mixed replay types');
      const key = match[1];
      const counts = match.slice(2).map(Number);
      if (key === 'Total') {
        assert(!totals, 'Duplicate totals');
        totals = counts;
      } else {
        assert(!summaries.has(key), 'Duplicate summary for ' + key);
        summaries.set(key, counts);
      }
    } else if (line === success) {
      passed = true;
    }
  }
  assert(digest && totals && alone.size === renders, 'Missing fixture digest, totals or playback controls');
  if (!negative) assert(summaries.size === total / renders, 'Expected all three recognizers and all thirteen phrases');
  const rows = [];
  const sum = [0, 0, 0, 0];
  for (const pack of packs) for (const phrase of phrases) {
    const key = pack + ' ' + phrase;
    const outcomes = events.get(key) || new Map();
    if (negative) assert.equal(outcomes.size, renders, 'Missing distractor result for ' + key);
    const counts = [0, 0, 0, 0];
    for (let id = 0; id < renders; id++) {
      const status = outcomes.get(id) || 'ok';
      counts[statuses.indexOf(status)]++;
      rows.push({ pack, phrase, id, status });
    }
    if (!negative) assert.deepEqual(counts, summaries.get(key), 'Detail disagrees with totals for ' + key);
    counts.forEach((n, i) => { sum[i] += n; });
  }
  assert.deepEqual(sum, totals, 'Incorrect totals');
  assert(passed || totals[2] + totals[3] > 0, 'Missing final routing check');
  return { digest, rows, totals, negative };
}

function compare(before, after) {
  assert.equal(before.digest, after.digest, 'Different audio fixtures');
  assert.equal(before.negative, after.negative, 'Different replay types');
  const report = ['Fixture SHA256 ' + before.digest, '',
    after.negative ? '         Chat Repeat   Miss  False' : 'Correct / ' + total + '     Repeat   Miss   Wrong'];
  const reasons = [];
  for (const [name, run] of [['Before', before], ['After ', after]]) {
    report.push(name + run.totals.map(n => String(n).padStart(7)).join(''));
  }
  const [correct, , missed, wrong] = after.totals;
  if (after.negative) {
    report.push('', 'Chat means no local control. The transcript may still be inaccurate.');
    for (const [i, row] of after.rows.entries()) {
      const old = before.rows[i].status;
      if (old !== row.status || row.status === 'missed' || row.status === 'wrong route')
        report.push(row.pack + ' render ' + row.id + '  ' + row.phrase + '  ' + old + ' -> ' + row.status);
    }
    if (missed) reasons.push('Missed interruptions');
    if (wrong) reasons.push('False controls on non-command speech');
    report.push('', reasons.length ? 'HOLD' : 'PASS on this fixture', ...reasons);
    return { text: report.join('\n'), passed: reasons.length === 0 };
  }
  if (correct < target) reasons.push('Need ' + target + ' correct routes for 90%');
  if (missed || wrong) reasons.push('Missed interruptions or wrong routes');
  const lost = before.rows.filter((r, i) => r.status === 'ok' && after.rows[i].status !== 'ok');
  const recovered = before.rows.filter((r, i) => r.status !== 'ok' && after.rows[i].status === 'ok');
  report.push('', 'Recovered ' + recovered.length + '   Lost ' + lost.length, '');
  for (const label of [...packs, ...commands]) {
    const count = run => run.rows.filter(r => (r.pack === label || r.phrase === label) && r.status === 'ok').length;
    const a = count(before), b = count(after);
    report.push(label.padEnd(40) + String(a).padStart(3) + ' -> ' + String(b).padStart(3));
    if (packs.includes(label) && b < a) reasons.push('Fewer correct routes for ' + label);
  }
  if (lost.some(r => protectedCommands.has(r.phrase))) reasons.push('Lost a previously recognized stop or pause');
  if (lost.length) report.push('', 'Lost cases', ...lost.map(r => r.pack + ' render ' + r.id + '  ' + r.phrase));
  report.push('', reasons.length ? 'HOLD' : 'PASS on this fixture', ...reasons);
  return { text: report.join('\n'), passed: reasons.length === 0 };
}

if (require.main === module) {
  try {
    assert(process.argv.length === 4, 'Usage: node tools/voice-score.cjs before.log after.log');
    const result = compare(...process.argv.slice(2).map(file => readLog(fs.readFileSync(file))));
    console.log(result.text);
    if (!result.passed) process.exitCode = 1;
  } catch (err) {
    console.error('Cannot compare: ' + err.message);
    process.exitCode = 2;
  }
}

module.exports = { readLog, compare };
