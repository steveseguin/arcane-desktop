#!/usr/bin/env node
// Compare two complete --echo-replay logs. Discard the actual transcript.
// The stock replay logs failed rows by render, and successes by subtraction.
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
const renders = 6;
const total = packs.length * commands.length * renders;
const target = Math.ceil(total * 0.9);

function readLog(bytes) {
  // Windows PowerShell redirects native output as UTF-16LE.
  const encoding = bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf16le' : 'utf8';
  const lines = bytes.toString(encoding).replace(/^\uFEFF/, '').split(/\r?\n/);
  const summaries = new Map();
  const failures = new Map();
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
    } else if ((match = /^(\w+) render (\d+) (held|wrong route|missed) (.+?) -> /.exec(line))) {
      const [, pack, id, status, phrase] = match;
      assert(packs.includes(pack) && commands.includes(phrase) && Number(id) < renders, 'Unknown failure row');
      const key = pack + ' ' + phrase;
      if (!failures.has(key)) failures.set(key, new Map());
      const rows = failures.get(key);
      assert(!rows.has(Number(id)), 'Duplicate failure for ' + key);
      rows.set(Number(id), status);
    } else if ((match = /^(.+) correct=(\d+) repeat=(\d+) missed=(\d+) wrong=(\d+)$/.exec(line))) {
      const key = match[1];
      const counts = match.slice(2).map(Number);
      if (key === 'Total') {
        assert(!totals, 'Duplicate totals');
        totals = counts;
      } else {
        assert(!summaries.has(key), 'Duplicate summary for ' + key);
        summaries.set(key, counts);
      }
    } else if (line === 'PASS no incorrect routes or missed interruptions in the fixed mix') {
      passed = true;
    }
  }
  assert(digest && totals && alone.size === renders, 'Missing fixture digest, totals or playback controls');
  assert(summaries.size === total / renders, 'Expected all three recognizers and all thirteen phrases');
  const rows = [];
  const sum = [0, 0, 0, 0];
  for (const pack of packs) for (const phrase of commands) {
    const key = pack + ' ' + phrase;
    const counts = summaries.get(key);
    assert(counts && counts.reduce((a, b) => a + b) === renders, 'Missing or incomplete ' + key);
    counts.forEach((n, i) => { sum[i] += n; });
    const outcomes = failures.get(key) || new Map();
    const failed = [...outcomes.values()];
    const actual = [renders - failed.length, ...['held', 'missed', 'wrong route'].map(
      status => failed.filter(s => s === status).length)];
    assert.deepEqual(actual, counts, 'Failure detail disagrees with totals for ' + key);
    for (let id = 0; id < renders; id++) rows.push({ pack, phrase, id, status: outcomes.get(id) || 'ok' });
  }
  assert.deepEqual(sum, totals, 'Incorrect totals');
  assert(passed || totals[2] + totals[3] > 0, 'Missing final routing check');
  return { digest, rows, totals };
}

function compare(before, after) {
  assert.equal(before.digest, after.digest, 'Different audio fixtures');
  const report = ['Fixture SHA256 ' + before.digest, '',
    'Correct / ' + total + '     Repeat   Miss   Wrong'];
  const reasons = [];
  for (const [name, run] of [['Before', before], ['After ', after]]) {
    report.push(name + run.totals.map(n => String(n).padStart(7)).join(''));
  }
  const [correct, , missed, wrong] = after.totals;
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
