// 零依赖 ISO/IEC 18004 QR Code 矩阵编码器（Byte mode，纠错等级 M，Version 1–10，含 8 掩码罚分择优）。
// 纯函数、无 DOM 依赖，可独立单测。

const EXP = new Uint8Array(512);
const LOG = new Uint8Array(256);
(() => {
  let v = 1;
  for (let i = 0; i < 255; i++) {
    EXP[i] = v;
    LOG[v] = i;
    v = (v << 1) ^ (v & 0x80 ? 0x11d : 0);
  }
  for (let i = 255; i < 512; i++) EXP[i] = EXP[i - 255];
})();

const gfMul = (a, b) => (a && b ? EXP[LOG[a] + LOG[b]] : 0);

function rsGenerator(degree) {
  let g = [1];
  for (let i = 0; i < degree; i++) {
    const next = new Array(g.length + 1).fill(0);
    for (let j = 0; j < g.length; j++) {
      next[j] ^= g[j];
      next[j + 1] ^= gfMul(g[j], EXP[i]);
    }
    g = next;
  }
  return g;
}

function rsRemainder(data, ecLen) {
  const gen = rsGenerator(ecLen);
  const out = new Uint8Array(ecLen);
  for (const b of data) {
    const factor = b ^ out[0];
    out.copyWithin(0, 1);
    out[ecLen - 1] = 0;
    if (factor) {
      for (let i = 0; i < ecLen; i++) out[i] ^= gfMul(gen[i + 1], factor);
    }
  }
  return out;
}

// ISO/IEC 18004 Table 9 & Table E.1 — Level M, Version 1..10:
// [totalDataCodewords, ecCodewordsPerBlock, totalBlocks, alignmentPositions]
const LEVEL_M = [
  null,
  [16, 10, 1, []],
  [28, 16, 1, [6, 18]],
  [44, 26, 1, [6, 22]],
  [64, 18, 2, [6, 26]],
  [86, 24, 2, [6, 30]],
  [108, 16, 4, [6, 34]],
  [124, 18, 4, [6, 22, 38]],
  [154, 22, 4, [6, 24, 42]],
  [182, 22, 5, [6, 26, 46]],
  [216, 26, 5, [6, 28, 50]],
];

const MASKS = [
  (r, c) => (r + c) % 2 === 0,
  (r) => r % 2 === 0,
  (_, c) => c % 3 === 0,
  (r, c) => (r + c) % 3 === 0,
  (r, c) => (Math.floor(r / 2) + Math.floor(c / 3)) % 2 === 0,
  (r, c) => ((r * c) % 2) + ((r * c) % 3) === 0,
  (r, c) => (((r * c) % 2) + ((r * c) % 3)) % 2 === 0,
  (r, c) => (((r + c) % 2) + ((r * c) % 3)) % 2 === 0,
];

function applyFormat(grid, size, mask) {
  // Error correction Level M = 00, mask = 3 bits
  const data = (0b00 << 3) | mask;
  let rem = data;
  for (let i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
  const fmt = ((data << 10) | rem) ^ 0x5412;

  for (let i = 0; i <= 5; i++) grid[8][i] = (fmt >> (14 - i)) & 1;
  grid[8][7] = (fmt >> 8) & 1;
  grid[8][8] = (fmt >> 7) & 1;
  grid[7][8] = (fmt >> 6) & 1;
  for (let i = 0; i <= 5; i++) grid[i][8] = (fmt >> i) & 1;

  for (let i = 0; i < 8; i++) grid[8][size - 1 - i] = (fmt >> i) & 1;
  for (let i = 0; i < 7; i++) grid[size - 1 - i][8] = (fmt >> (14 - i)) & 1;
}

function penaltyScore(grid, size) {
  let score = 0;

  // Rule 1: 连续 5 个及以上同色模块
  for (let r = 0; r < size; r++) {
    let runH = 1;
    let runV = 1;
    for (let c = 1; c < size; c++) {
      if (grid[r][c] === grid[r][c - 1]) {
        runH++;
        if (runH === 5) score += 3;
        else if (runH > 5) score += 1;
      } else runH = 1;

      if (grid[c][r] === grid[c - 1][r]) {
        runV++;
        if (runV === 5) score += 3;
        else if (runV > 5) score += 1;
      } else runV = 1;
    }
  }

  // Rule 2: 2x2 同色块
  for (let r = 0; r < size - 1; r++) {
    for (let c = 0; c < size - 1; c++) {
      const v = grid[r][c];
      if (v === grid[r][c + 1] && v === grid[r + 1][c] && v === grid[r + 1][c + 1]) score += 3;
    }
  }

  // Rule 3: 类定位图案 1:1:3:1:1 前后带 4 白模块
  const matchPattern = (get, i) => {
    const a = get(i) && !get(i + 1) && get(i + 2) && get(i + 3) && get(i + 4) && !get(i + 5) && get(i + 6)
      && !get(i + 7) && !get(i + 8) && !get(i + 9) && !get(i + 10);
    const b = !get(i) && !get(i + 1) && !get(i + 2) && !get(i + 3)
      && get(i + 4) && !get(i + 5) && get(i + 6) && get(i + 7) && get(i + 8) && !get(i + 9) && get(i + 10);
    return a || b;
  };
  for (let r = 0; r < size; r++) {
    for (let c = 0; c <= size - 11; c++) {
      if (matchPattern((k) => grid[r][k], c)) score += 40;
      if (matchPattern((k) => grid[k][r], c)) score += 40;
    }
  }

  // Rule 4: 暗模块比例偏离 50%
  let dark = 0;
  for (let r = 0; r < size; r++) for (let c = 0; c < size; c++) dark += grid[r][c];
  const ratio = Math.abs(dark * 20 - size * size * 10);
  score += Math.floor(ratio / (size * size)) * 10;

  return score;
}

/** 将 UTF-8 字符串编码为标准 QR 矩阵（返回 { version, size, mask, grid }）。 */
export function encodeQr(text) {
  if (typeof text !== 'string' || !text.length) throw new Error('二维码内容不能为空');
  const bytes = new TextEncoder().encode(text);

  let version = 0;
  for (let v = 1; v < LEVEL_M.length; v++) {
    const countBits = v >= 10 ? 16 : 8;
    const totalBits = 4 + countBits + bytes.length * 8;
    if (totalBits <= LEVEL_M[v][0] * 8) {
      version = v;
      break;
    }
  }
  if (!version) throw new Error('二维码链接过长，超出支持容量');

  const [cap, ecLen, blocks, align] = LEVEL_M[version];
  const countBits = version >= 10 ? 16 : 8;
  const bits = [];
  const pushBits = (val, len) => {
    for (let i = len - 1; i >= 0; i--) bits.push((val >> i) & 1);
  };
  pushBits(0b0100, 4); // Byte mode
  pushBits(bytes.length, countBits);
  for (const b of bytes) pushBits(b, 8);
  pushBits(0, Math.min(4, cap * 8 - bits.length));
  while (bits.length % 8) bits.push(0);

  const code = [];
  for (let i = 0; i < bits.length; i += 8) {
    let byte = 0;
    for (let j = 0; j < 8; j++) byte = (byte << 1) | bits[i + j];
    code.push(byte);
  }
  let pad = 0xec;
  while (code.length < cap) {
    code.push(pad);
    pad = pad === 0xec ? 0x11 : 0xec;
  }

  const shortLen = Math.floor(cap / blocks);
  const extra = cap % blocks;
  const shortCount = blocks - extra;
  const dataBlocks = [];
  const ecBlocks = [];
  let pos = 0;
  for (let b = 0; b < blocks; b++) {
    const len = shortLen + (b >= shortCount ? 1 : 0);
    const slice = code.slice(pos, pos + len);
    pos += len;
    dataBlocks.push(slice);
    ecBlocks.push(rsRemainder(slice, ecLen));
  }

  const stream = [];
  const maxDataLen = shortLen + (extra ? 1 : 0);
  for (let i = 0; i < maxDataLen; i++) {
    for (const db of dataBlocks) if (i < db.length) stream.push(db[i]);
  }
  for (let i = 0; i < ecLen; i++) {
    for (const eb of ecBlocks) stream.push(eb[i]);
  }

  const size = version * 4 + 17;
  const base = Array.from({ length: size }, () => new Uint8Array(size));
  const fixed = Array.from({ length: size }, () => new Uint8Array(size));
  const setFixed = (r, c, val) => {
    if (r < 0 || c < 0 || r >= size || c >= size) return;
    base[r][c] = val ? 1 : 0;
    fixed[r][c] = 1;
  };

  const finder = (r0, c0) => {
    for (let r = -1; r <= 7; r++) {
      for (let c = -1; c <= 7; c++) {
        const inside = r >= 0 && r <= 6 && c >= 0 && c <= 6;
        const ring = r === 0 || r === 6 || c === 0 || c === 6;
        const core = r >= 2 && r <= 4 && c >= 2 && c <= 4;
        setFixed(r0 + r, c0 + c, inside && (ring || core));
      }
    }
  };
  finder(0, 0);
  finder(0, size - 7);
  finder(size - 7, 0);

  for (let i = 8; i < size - 8; i++) {
    setFixed(6, i, i % 2 === 0);
    setFixed(i, 6, i % 2 === 0);
  }
  setFixed(size - 8, 8, 1);

  const firstAlign = align[0];
  const lastAlign = align.at(-1);
  for (const r of align) {
    for (const c of align) {
      if ((r === firstAlign && c === firstAlign) || (r === firstAlign && c === lastAlign) || (r === lastAlign && c === firstAlign)) continue;
      for (let dr = -2; dr <= 2; dr++) {
        for (let dc = -2; dc <= 2; dc++) {
          setFixed(r + dr, c + dc, Math.max(Math.abs(dr), Math.abs(dc)) !== 1);
        }
      }
    }
  }

  // 预留格式区
  for (let i = 0; i < 9; i++) {
    if (i !== 6) {
      fixed[8][i] = 1;
      fixed[i][8] = 1;
    }
  }
  for (let i = 0; i < 8; i++) {
    fixed[8][size - 1 - i] = 1;
    fixed[size - 1 - i][8] = 1;
  }

  // Version >= 7 写入 18 位版本信息
  if (version >= 7) {
    let rem = version;
    for (let i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1f25);
    const vbits = (version << 12) | rem;
    for (let i = 0; i < 18; i++) {
      const bit = (vbits >> i) & 1;
      const a = Math.floor(i / 3);
      const b = size - 11 + (i % 3);
      setFixed(a, b, bit);
      setFixed(b, a, bit);
    }
  }

  // 写入未掩码的数据与纠错码字位
  let bitIdx = 0;
  let up = true;
  for (let right = size - 1; right >= 1; right -= 2) {
    if (right === 6) right = 5;
    for (let vert = 0; vert < size; vert++) {
      const r = up ? size - 1 - vert : vert;
      for (let j = 0; j < 2; j++) {
        const c = right - j;
        if (fixed[r][c]) continue;
        const byte = stream[bitIdx >> 3] ?? 0;
        base[r][c] = (byte >> (7 - (bitIdx & 7))) & 1;
        bitIdx++;
      }
    }
    up = !up;
  }

  // 在全部 8 种掩码中择罚分最低者
  let bestMask = 0;
  let bestGrid = null;
  let bestScore = Infinity;
  for (let mask = 0; mask < 8; mask++) {
    const fn = MASKS[mask];
    const grid = base.map((row, r) => {
      const copy = new Uint8Array(row);
      for (let c = 0; c < size; c++) {
        if (!fixed[r][c] && fn(r, c)) copy[c] ^= 1;
      }
      return copy;
    });
    applyFormat(grid, size, mask);
    const score = penaltyScore(grid, size);
    if (score < bestScore) {
      bestScore = score;
      bestMask = mask;
      bestGrid = grid;
    }
  }

  return { version, size, mask: bestMask, grid: bestGrid };
}
