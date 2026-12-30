import test from 'node:test';
import assert from 'node:assert/strict';
import { availableInsertTabs, classifyVariantFilter, filterVariants, visibleVariantFilters } from '../../../src/Suban/wwwroot/inserts-core.js';

test('availableInsertTabs returns only tabs backed by real content', () => {
  assert.deepEqual(availableInsertTabs({ figureCount: 0, caseCount: 0, xrefCount: 0, variantCount: 0 }), []);
  const tabs = availableInsertTabs({ figureCount: 2, caseCount: 0, xrefCount: 3, variantCount: 15 });
  assert.deepEqual(tabs.map((t) => t.kind), ['figure', 'xref', 'variant']);
  assert.equal(tabs[2].count, 15);
});

test('classifyVariantFilter and filterVariants separate anchored and unanchored items cleanly', () => {
  const list = [
    { id: 'v1', anchored: true, verdict: '底本是', kind: '底本是' },
    { id: 'v2', anchored: false, verdict: '存疑', kind: '存疑' },
    { id: 'v3', anchored: true, verdict: '两通', kind: '两通' },
    { id: 'v4', anchored: true, verdict: '疑误', kind: '疑误' },
    { id: 'v5', anchored: true, verdict: '對校本是', kind: '對校本是' },
    { id: 'v6', anchored: true, verdict: '', kind: '校勘' },
  ];
  assert.equal(classifyVariantFilter(list[0]), '底本是');
  assert.equal(classifyVariantFilter(list[1]), '存疑');
  assert.equal(classifyVariantFilter(list[2]), '两通');
  assert.equal(classifyVariantFilter(list[3]), '疑误');
  assert.equal(classifyVariantFilter(list[4]), '对校本是');
  assert.equal(classifyVariantFilter(list[5]), '其余');

  const all = filterVariants(list, '全部');
  assert.equal(all.anchored.length, 5);
  assert.equal(all.unanchored.length, 1);

  const doubt = filterVariants(list, '存疑');
  assert.equal(doubt.anchored.length, 0);
  assert.equal(doubt.unanchored.length, 1);
  assert.equal(doubt.unanchored[0].id, 'v2');

  const compareWins = filterVariants(list, '对校本是');
  assert.equal(compareWins.anchored.length, 1);
  assert.equal(compareWins.anchored[0].id, 'v5');
});

test('confirmed transcription errors keep their own filter in either script', () => {
  const rows = [
    { verdict: '錄文誤', anchored: true },
    { verdict: '录文误', anchored: false },
    { verdict: '存疑', anchored: true },
  ];
  assert.deepEqual(visibleVariantFilters(rows), [
    { label: '全部', count: 3 },
    { label: '存疑', count: 1 },
    { label: '录文误', count: 2 },
  ]);
  assert.deepEqual(filterVariants(rows, '录文误'), { anchored: [rows[0]], unanchored: [rows[1]] });
});

test('visibleVariantFilters omits redundant switcher when all items share a single category', () => {
  const uncategorized = [
    { id: 'v1', anchored: true, verdict: '', kind: '校勘' },
    { id: 'v2', anchored: true, verdict: '', kind: '校勘' },
  ];
  assert.deepEqual(visibleVariantFilters(uncategorized), []);

  const mixed = [
    { id: 'v1', anchored: true, verdict: '底本是', kind: '底本是' },
    { id: 'v2', anchored: true, verdict: '對校本是', kind: '對校本是' },
    { id: 'v3', anchored: true, verdict: '两通', kind: '两通' },
  ];
  assert.deepEqual(
    visibleVariantFilters(mixed),
    [
      { label: '全部', count: 3 },
      { label: '底本是', count: 1 },
      { label: '对校本是', count: 1 },
      { label: '两通', count: 1 },
    ],
  );
});
