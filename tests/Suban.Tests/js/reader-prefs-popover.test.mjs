import test from 'node:test';
import assert from 'node:assert/strict';
import { DEFAULT_PREFS, normalizePrefs } from '../../../src/Suban/wwwroot/reader-prefs-core.js';
import { computePopoverPosition } from '../../../src/Suban/wwwroot/popover-pos.js';

test('normalizePrefs fills defaults and sanitizes invalid values', () => {
  assert.deepEqual(normalizePrefs(null), DEFAULT_PREFS);
  assert.deepEqual(normalizePrefs({ size: 99, leading: 'huge', noteMode: 'bogus', pure: 'yes' }), DEFAULT_PREFS);
  const clean = normalizePrefs({
    size: 4,
    leading: 'loose',
    measure: 'wide',
    indent: 'indent',
    noteMode: 'long',
    noteFont: 'serif',
    palette: 'mono',
    paper: 'grain',
    pure: true,
    parallel: true,
    parallelForeign: false,
    parallelSwap: true,
    parallelMask: true,
    parallelMobile: 'peek',
    hiddenLayers: { 'nanjing-jizhu': ['lu', 123, 'yu'] },
  });
  assert.equal(clean.size, 4);
  assert.equal(clean.leading, 'loose');
  assert.equal(clean.measure, 'wide');
  assert.equal(clean.indent, 'indent');
  assert.equal(clean.noteMode, 'long');
  assert.equal(clean.noteFont, 'serif');
  assert.equal(clean.palette, 'mono');
  assert.equal(clean.paper, 'grain');
  assert.equal(clean.pure, true);
  assert.equal(clean.parallel, true);
  assert.equal(clean.parallelForeign, false);
  assert.equal(clean.parallelSwap, true);
  assert.equal(clean.parallelMask, true);
  assert.equal(clean.parallelMobile, 'peek');
  assert.deepEqual(clean.hiddenLayers, { 'nanjing-jizhu': ['lu', 'yu'] });
});

test('computePopoverPosition places above anchor when room permits and flips below near header', () => {
  const above = computePopoverPosition(
    { left: 500, right: 520, top: 380, bottom: 404, width: 20, height: 24 },
    { width: 320, height: 180 },
    { width: 1280, height: 800, headerBottom: 80 },
  );
  assert.equal(above.placement, 'top');
  assert.ok(above.top < 380);
  assert.equal(above.left, 350);
  assert.equal(above.arrowX, 160);

  const below = computePopoverPosition(
    { left: 500, right: 520, top: 120, bottom: 144, width: 20, height: 24 },
    { width: 320, height: 180 },
    { width: 1280, height: 800, headerBottom: 80 },
  );
  assert.equal(below.placement, 'bottom');
  assert.ok(below.top > 144);
});

test('computePopoverPosition clamps horizontally within viewport and keeps arrow on anchor center', () => {
  const rightEdge = computePopoverPosition(
    { left: 1220, right: 1240, top: 400, bottom: 424, width: 20, height: 24 },
    { width: 340, height: 160 },
    { width: 1280, height: 800, headerBottom: 80 },
  );
  assert.equal(rightEdge.left, 1280 - 340 - 12);
  assert.ok(rightEdge.arrowX > 250 && rightEdge.arrowX < 328);

  const leftEdge = computePopoverPosition(
    { left: 20, right: 40, top: 400, bottom: 424, width: 20, height: 24 },
    { width: 340, height: 160 },
    { width: 1280, height: 800, headerBottom: 80 },
  );
  assert.equal(leftEdge.left, 12);
  assert.equal(leftEdge.arrowX, 18);
});
