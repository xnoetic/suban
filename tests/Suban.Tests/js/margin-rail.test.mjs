import test from 'node:test';
import assert from 'node:assert/strict';
import { groupDenseNotes, solveVerticalCollisions } from '../../../src/Suban/wwwroot/margin-rail-core.js';

test('groupDenseNotes groups 3+ short notes within the same paragraph and keeps sparse notes separate', () => {
  const items = [
    { id: 'n1', blockAt: 100, text: '音硬下同', kind: 'inote' },
    { id: 'n2', blockAt: 100, text: '一作微', kind: 'inote' },
    { id: 'n3', blockAt: 100, text: '一云秋脉', kind: 'inote' },
    { id: 'n4', blockAt: 200, text: '这是一条单独出现的较长批注内容', kind: 'inote' },
    { id: 'v1', blockAt: 200, text: '底本大对校本太', kind: 'vref' },
  ];
  const grouped = groupDenseNotes(items, 3);
  assert.equal(grouped.length, 3);
  assert.equal(grouped[0].grouped, true);
  assert.equal(grouped[0].items.length, 3);
  assert.equal(grouped[1].grouped, false);
  assert.equal(grouped[1].items[0].id, 'n4');
  assert.equal(grouped[2].grouped, false);
  assert.equal(grouped[2].items[0].id, 'v1');
});

test('the long lists in 五行精纪 retain order and fit the available circled numbers', () => {
  for (const count of [20, 21, 41, 197]) {
    const items = Array.from({ length: count }, (_, i) => ({ id: i, blockAt: 1, text: '天水' }));
    const groups = groupDenseNotes(items);
    assert.ok(groups.every(g => g.grouped && g.items.length >= 3 && g.items.length <= 20));
    assert.deepEqual(groups.flatMap(g => g.items), items);
  }
});

test('solveVerticalCollisions keeps margin notes and user slips strictly non-overlapping', () => {
  const entries = [
    { id: 'note-1', y: 120, height: 64 },
    { id: 'slip-1', y: 140, height: 90 },
    { id: 'note-2', y: 150, height: 52 },
    { id: 'note-3', y: 500, height: 48 },
  ];
  const placed = solveVerticalCollisions(entries, 12);
  assert.deepEqual(
    placed.map((p) => [p.id, p.top]),
    [
      ['note-1', 120],
      ['slip-1', 196], // 120 + 64 + 12
      ['note-2', 298], // 196 + 90 + 12
      ['note-3', 500],
    ],
  );
  // 校验任意相邻两条间隔 >= 12px
  for (let i = 1; i < placed.length; i++) {
    assert.ok(placed[i].top >= placed[i - 1].top + placed[i - 1].height + 12);
  }
});

test('long notes stay separate and supplementary characters each count once', () => {
  const items = ['甲', '𥙷'.repeat(36), '丙', '丁'.repeat(37), '戊', '己'].map(text => ({ blockAt: 5, text }));
  const groups = groupDenseNotes(items);
  assert.deepEqual(groups.map(g => g.items.length), [3, 1, 1, 1]);
  assert.equal(groups[0].grouped, true);
  assert.equal(groups[1].grouped, false);
});

test('a group only gathers notes within maxSpan below its first anchor, so later notes in a long paragraph stay beside their own lines', () => {
  const at = (id, y) => ({ id, blockAt: 7, text: '一作微', y });
  const items = [at('a', 100), at('b', 150), at('c', 250), at('d', 700), at('e', 1500), at('f', 1540), at('g', 1560), at('h', 1700)];
  const groups = groupDenseNotes(items, 3, 180);
  assert.deepEqual(groups.map(g => g.items.map(i => i.id).join('')), ['abc', 'd', 'efg', 'h']);
  assert.deepEqual(groups.map(g => g.grouped), [true, false, true, false]);
  assert.deepEqual(groups.flatMap(g => g.items), items);
  // 没有位置信息时仍按段落收束。
  const bare = items.map(({ y, ...rest }) => rest);
  assert.deepEqual(groupDenseNotes(bare, 3, 180).map(g => g.items.length), [8]);
});
