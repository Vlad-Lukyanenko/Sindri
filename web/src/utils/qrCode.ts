/**
 * Pure TypeScript ISO/IEC 18004 QR Code encoder (Byte mode, Error Correction Level M, Versions 1-14).
 * Zero external dependencies.
 */

interface VersionSpec {
  version: number;
  ecPerBlock: number;
  g1Blocks: number;
  g1DataCw: number;
  g2Blocks: number;
  g2DataCw: number;
  alignments: readonly number[];
}

const VERSION_SPECS: readonly VersionSpec[] = [
  { version: 1, ecPerBlock: 10, g1Blocks: 1, g1DataCw: 16, g2Blocks: 0, g2DataCw: 0, alignments: [] },
  { version: 2, ecPerBlock: 16, g1Blocks: 1, g1DataCw: 28, g2Blocks: 0, g2DataCw: 0, alignments: [6, 18] },
  { version: 3, ecPerBlock: 26, g1Blocks: 1, g1DataCw: 44, g2Blocks: 0, g2DataCw: 0, alignments: [6, 22] },
  { version: 4, ecPerBlock: 18, g1Blocks: 2, g1DataCw: 32, g2Blocks: 0, g2DataCw: 0, alignments: [6, 26] },
  { version: 5, ecPerBlock: 24, g1Blocks: 2, g1DataCw: 43, g2Blocks: 0, g2DataCw: 0, alignments: [6, 30] },
  { version: 6, ecPerBlock: 16, g1Blocks: 4, g1DataCw: 27, g2Blocks: 0, g2DataCw: 0, alignments: [6, 34] },
  { version: 7, ecPerBlock: 18, g1Blocks: 4, g1DataCw: 31, g2Blocks: 0, g2DataCw: 0, alignments: [6, 22, 38] },
  { version: 8, ecPerBlock: 22, g1Blocks: 2, g1DataCw: 38, g2Blocks: 2, g2DataCw: 39, alignments: [6, 24, 42] },
  { version: 9, ecPerBlock: 22, g1Blocks: 3, g1DataCw: 36, g2Blocks: 2, g2DataCw: 37, alignments: [6, 26, 46] },
  { version: 10, ecPerBlock: 26, g1Blocks: 4, g1DataCw: 43, g2Blocks: 1, g2DataCw: 44, alignments: [6, 28, 50] },
  { version: 11, ecPerBlock: 30, g1Blocks: 1, g1DataCw: 50, g2Blocks: 4, g2DataCw: 51, alignments: [6, 30, 54] },
  { version: 12, ecPerBlock: 22, g1Blocks: 6, g1DataCw: 36, g2Blocks: 2, g2DataCw: 37, alignments: [6, 32, 58] },
  { version: 13, ecPerBlock: 22, g1Blocks: 8, g1DataCw: 37, g2Blocks: 1, g2DataCw: 38, alignments: [6, 34, 62] },
  { version: 14, ecPerBlock: 24, g1Blocks: 4, g1DataCw: 40, g2Blocks: 5, g2DataCw: 41, alignments: [6, 26, 46, 66] },
];

const GF_EXP = new Uint8Array(512);
const GF_LOG = new Uint8Array(256);
(() => {
  let x = 1;
  for (let i = 0; i < 255; i++) {
    GF_EXP[i] = x;
    GF_LOG[x] = i;
    x <<= 1;
    if (x & 0x100) {
      x ^= 0x11d;
    }
  }
  for (let i = 255; i < 512; i++) {
    GF_EXP[i] = GF_EXP[i - 255];
  }
})();

function gfMul(a: number, b: number): number {
  if (a === 0 || b === 0) return 0;
  return GF_EXP[GF_LOG[a] + GF_LOG[b]];
}

function rsGeneratorPoly(degree: number): Uint8Array {
  let poly = new Uint8Array([1]);
  for (let i = 0; i < degree; i++) {
    const next = new Uint8Array(poly.length + 1);
    const factor = GF_EXP[i];
    for (let j = 0; j < poly.length; j++) {
      next[j] ^= poly[j];
      next[j + 1] ^= gfMul(poly[j], factor);
    }
    poly = next;
  }
  return poly;
}

function rsComputeEcc(data: Uint8Array, ecCount: number): Uint8Array {
  const gen = rsGeneratorPoly(ecCount);
  const rem = new Uint8Array(ecCount);
  for (let i = 0; i < data.length; i++) {
    const factor = data[i] ^ rem[0];
    rem.copyWithin(0, 1);
    rem[ecCount - 1] = 0;
    for (let j = 0; j < ecCount; j++) {
      rem[j] ^= gfMul(gen[j + 1], factor);
    }
  }
  return rem;
}

function pushBits(bits: number[], value: number, count: number): void {
  for (let i = count - 1; i >= 0; i--) {
    bits.push((value >>> i) & 1);
  }
}

function encodeDataCodewords(bytes: Uint8Array, spec: VersionSpec): Uint8Array {
  const totalDataCw = spec.g1Blocks * spec.g1DataCw + spec.g2Blocks * spec.g2DataCw;
  const maxDataBits = totalDataCw * 8;
  const charCountBits = spec.version <= 9 ? 8 : 16;

  const bits: number[] = [];
  // Mode indicator 0100 (Byte mode)
  pushBits(bits, 0b0100, 4);
  pushBits(bits, bytes.length, charCountBits);
  for (let i = 0; i < bytes.length; i++) {
    pushBits(bits, bytes[i], 8);
  }

  // Terminator (up to 4 zero bits)
  const terminatorLen = Math.min(4, maxDataBits - bits.length);
  for (let i = 0; i < terminatorLen; i++) {
    bits.push(0);
  }

  // Pad to byte boundary
  while (bits.length % 8 !== 0) {
    bits.push(0);
  }

  const out = new Uint8Array(totalDataCw);
  const byteCount = bits.length / 8;
  for (let i = 0; i < byteCount; i++) {
    let b = 0;
    for (let bit = 0; bit < 8; bit++) {
      b = (b << 1) | bits[i * 8 + bit];
    }
    out[i] = b;
  }

  const padBytes = [0xec, 0x11];
  for (let i = byteCount; i < totalDataCw; i++) {
    out[i] = padBytes[(i - byteCount) & 1];
  }

  return out;
}

function buildFinalCodewords(bytes: Uint8Array, spec: VersionSpec): Uint8Array {
  const data = encodeDataCodewords(bytes, spec);
  const blocks: { data: Uint8Array; ecc: Uint8Array }[] = [];
  let offset = 0;

  for (let i = 0; i < spec.g1Blocks; i++) {
    const slice = data.subarray(offset, offset + spec.g1DataCw);
    blocks.push({ data: slice, ecc: rsComputeEcc(slice, spec.ecPerBlock) });
    offset += spec.g1DataCw;
  }
  for (let i = 0; i < spec.g2Blocks; i++) {
    const slice = data.subarray(offset, offset + spec.g2DataCw);
    blocks.push({ data: slice, ecc: rsComputeEcc(slice, spec.ecPerBlock) });
    offset += spec.g2DataCw;
  }

  const maxDataLen = Math.max(spec.g1DataCw, spec.g2DataCw);
  const totalCw = data.length + blocks.length * spec.ecPerBlock;
  const result = new Uint8Array(totalCw);
  let pos = 0;

  for (let col = 0; col < maxDataLen; col++) {
    for (let b = 0; b < blocks.length; b++) {
      if (col < blocks[b].data.length) {
        result[pos++] = blocks[b].data[col];
      }
    }
  }
  for (let col = 0; col < spec.ecPerBlock; col++) {
    for (let b = 0; b < blocks.length; b++) {
      result[pos++] = blocks[b].ecc[col];
    }
  }

  return result;
}

function computeFormatBits(mask: number): number {
  // Error correction level M = 00
  const data = (0b00 << 3) | mask;
  let rem = data << 10;
  for (let i = 4; i >= 0; i--) {
    if ((rem >>> (i + 10)) & 1) {
      rem ^= 0x537 << i;
    }
  }
  return ((data << 10) | rem) ^ 0x5412;
}

function computeVersionBits(version: number): number {
  let rem = version << 12;
  for (let i = 5; i >= 0; i--) {
    if ((rem >>> (i + 12)) & 1) {
      rem ^= 0x1f25 << i;
    }
  }
  return (version << 12) | rem;
}

function isMaskMatch(mask: number, row: number, col: number): boolean {
  switch (mask) {
    case 0: return (row + col) % 2 === 0;
    case 1: return row % 2 === 0;
    case 2: return col % 3 === 0;
    case 3: return (row + col) % 3 === 0;
    case 4: return (Math.floor(row / 2) + Math.floor(col / 3)) % 2 === 0;
    case 5: return ((row * col) % 2) + ((row * col) % 3) === 0;
    case 6: return (((row * col) % 2) + ((row * col) % 3)) % 2 === 0;
    case 7: return (((row + col) % 2) + ((row * col) % 3)) % 2 === 0;
    default: return false;
  }
}

function evaluatePenalty(matrix: boolean[][]): number {
  const size = matrix.length;
  let penalty = 0;

  // N1: 5+ consecutive same-color modules in row or column
  for (let r = 0; r < size; r++) {
    let runColor = matrix[r][0];
    let runLen = 1;
    for (let c = 1; c < size; c++) {
      if (matrix[r][c] === runColor) {
        runLen++;
      } else {
        if (runLen >= 5) penalty += 3 + (runLen - 5);
        runColor = matrix[r][c];
        runLen = 1;
      }
    }
    if (runLen >= 5) penalty += 3 + (runLen - 5);
  }

  for (let c = 0; c < size; c++) {
    let runColor = matrix[0][c];
    let runLen = 1;
    for (let r = 1; r < size; r++) {
      if (matrix[r][c] === runColor) {
        runLen++;
      } else {
        if (runLen >= 5) penalty += 3 + (runLen - 5);
        runColor = matrix[r][c];
        runLen = 1;
      }
    }
    if (runLen >= 5) penalty += 3 + (runLen - 5);
  }

  // N2: 2x2 blocks of same color
  for (let r = 0; r < size - 1; r++) {
    for (let c = 0; c < size - 1; c++) {
      const color = matrix[r][c];
      if (
        matrix[r][c + 1] === color &&
        matrix[r + 1][c] === color &&
        matrix[r + 1][c + 1] === color
      ) {
        penalty += 3;
      }
    }
  }

  // N3: finder-like 1:1:3:1:1 patterns
  const checkLine = (getBit: (i: number) => boolean) => {
    for (let i = 0; i <= size - 11; i++) {
      const p1 =
        getBit(i) && !getBit(i + 1) && getBit(i + 2) && getBit(i + 3) &&
        getBit(i + 4) && !getBit(i + 5) && getBit(i + 6) &&
        !getBit(i + 7) && !getBit(i + 8) && !getBit(i + 9) && !getBit(i + 10);
      const p2 =
        !getBit(i) && !getBit(i + 1) && !getBit(i + 2) && !getBit(i + 3) &&
        getBit(i + 4) && !getBit(i + 5) && getBit(i + 6) &&
        getBit(i + 7) && getBit(i + 8) && !getBit(i + 9) && getBit(i + 10);
      if (p1 || p2) penalty += 40;
    }
  };
  for (let i = 0; i < size; i++) {
    checkLine((c) => matrix[i][c]);
    checkLine((r) => matrix[r][i]);
  }

  // N4: dark module ratio deviation from 50%
  let darkCount = 0;
  for (let r = 0; r < size; r++) {
    for (let c = 0; c < size; c++) {
      if (matrix[r][c]) darkCount++;
    }
  }
  const percent = (darkCount * 100) / (size * size);
  const k = Math.floor(Math.abs(percent - 50) / 5);
  penalty += k * 10;

  return penalty;
}

function buildFunctionGrid(spec: VersionSpec): {
  modules: boolean[][];
  isFunction: boolean[][];
} {
  const size = spec.version * 4 + 17;
  const modules = Array.from({ length: size }, () => Array<boolean>(size).fill(false));
  const isFunction = Array.from({ length: size }, () => Array<boolean>(size).fill(false));

  const setFunc = (r: number, c: number, dark: boolean) => {
    if (r < 0 || r >= size || c < 0 || c >= size) return;
    modules[r][c] = dark;
    isFunction[r][c] = true;
  };

  const drawFinder = (top: number, left: number) => {
    for (let dr = -1; dr <= 7; dr++) {
      for (let dc = -1; dc <= 7; dc++) {
        const r = top + dr;
        const c = left + dc;
        if (r < 0 || r >= size || c < 0 || c >= size) continue;
        const inOuter = dr >= 0 && dr <= 6 && dc >= 0 && dc <= 6;
        const dist = Math.max(Math.abs(dr - 3), Math.abs(dc - 3));
        const dark = inOuter && (dist === 3 || dist <= 1);
        setFunc(r, c, dark);
      }
    }
  };

  drawFinder(0, 0);
  drawFinder(0, size - 7);
  drawFinder(size - 7, 0);

  // Timing patterns
  for (let i = 8; i < size - 8; i++) {
    setFunc(6, i, i % 2 === 0);
    setFunc(i, 6, i % 2 === 0);
  }

  // Alignment patterns
  const pos = spec.alignments;
  for (let i = 0; i < pos.length; i++) {
    for (let j = 0; j < pos.length; j++) {
      const cr = pos[i];
      const cc = pos[j];
      const overlapsFinder =
        (cr <= 8 && cc <= 8) ||
        (cr <= 8 && cc >= size - 9) ||
        (cr >= size - 9 && cc <= 8);
      if (overlapsFinder) continue;

      for (let dr = -2; dr <= 2; dr++) {
        for (let dc = -2; dc <= 2; dc++) {
          const dist = Math.max(Math.abs(dr), Math.abs(dc));
          setFunc(cr + dr, cc + dc, dist === 2 || dist === 0);
        }
      }
    }
  }

  // Reserve format info strips
  for (let i = 0; i <= 8; i++) {
    if (i !== 6) {
      isFunction[8][i] = true;
      isFunction[i][8] = true;
    }
  }
  for (let i = 0; i < 8; i++) {
    isFunction[8][size - 1 - i] = true;
  }
  for (let i = 0; i < 7; i++) {
    isFunction[size - 1 - i][8] = true;
  }
  // Dark module
  setFunc(size - 8, 8, true);

  // Version info (versions >= 7)
  if (spec.version >= 7) {
    const vBits = computeVersionBits(spec.version);
    for (let i = 0; i < 18; i++) {
      const bit = ((vBits >>> i) & 1) === 1;
      const a = Math.floor(i / 3);
      const b = i % 3;
      setFunc(a, size - 11 + b, bit);
      setFunc(size - 11 + b, a, bit);
    }
  }

  return { modules, isFunction };
}

function applyFormatInfo(modules: boolean[][], mask: number): void {
  const size = modules.length;
  const bits = computeFormatBits(mask);

  for (let i = 0; i <= 5; i++) {
    const dark = ((bits >>> i) & 1) === 1;
    modules[8][i] = dark;
  }
  modules[8][7] = ((bits >>> 6) & 1) === 1;
  modules[8][8] = ((bits >>> 7) & 1) === 1;
  modules[7][8] = ((bits >>> 8) & 1) === 1;
  for (let i = 9; i < 15; i++) {
    modules[14 - i][8] = ((bits >>> i) & 1) === 1;
  }

  for (let i = 0; i < 8; i++) {
    modules[8][size - 1 - i] = ((bits >>> i) & 1) === 1;
  }
  for (let i = 8; i < 15; i++) {
    modules[size - 15 + i][8] = ((bits >>> i) & 1) === 1;
  }
}

function placeCodewords(
  modules: boolean[][],
  isFunction: boolean[][],
  codewords: Uint8Array,
): void {
  const size = modules.length;
  const totalBits = codewords.length * 8;
  let bitIndex = 0;
  let upward = true;

  for (let right = size - 1; right >= 1; right -= 2) {
    if (right === 6) right = 5;
    for (let step = 0; step < size; step++) {
      const row = upward ? size - 1 - step : step;
      for (let dx = 0; dx < 2; dx++) {
        const col = right - dx;
        if (isFunction[row][col]) continue;
        let dark = false;
        if (bitIndex < totalBits) {
          const cw = codewords[bitIndex >>> 3];
          dark = ((cw >>> (7 - (bitIndex & 7))) & 1) === 1;
          bitIndex++;
        }
        modules[row][col] = dark;
      }
    }
    upward = !upward;
  }
}

export function generateQrMatrix(text: string): boolean[][] {
  const bytes = new TextEncoder().encode(text);
  const spec = VERSION_SPECS.find((s) => {
    const totalDataCw = s.g1Blocks * s.g1DataCw + s.g2Blocks * s.g2DataCw;
    const headerBits = 4 + (s.version <= 9 ? 8 : 16);
    return headerBits + bytes.length * 8 <= totalDataCw * 8;
  });

  if (!spec) {
    throw new Error("QR payload exceeds supported length.");
  }

  const codewords = buildFinalCodewords(bytes, spec);
  const { modules: baseModules, isFunction } = buildFunctionGrid(spec);
  placeCodewords(baseModules, isFunction, codewords);

  const size = baseModules.length;
  let bestMatrix: boolean[][] | null = null;
  let bestPenalty = Infinity;

  for (let mask = 0; mask < 8; mask++) {
    const candidate = baseModules.map((row, r) =>
      row.map((val, c) => (isFunction[r][c] ? val : val !== isMaskMatch(mask, r, c))),
    );
    applyFormatInfo(candidate, mask);
    const penalty = evaluatePenalty(candidate);
    if (penalty < bestPenalty) {
      bestPenalty = penalty;
      bestMatrix = candidate;
    }
  }

  return bestMatrix ?? Array.from({ length: size }, () => Array<boolean>(size).fill(false));
}

export function qrMatrixToSvgPath(matrix: boolean[][]): string {
  const parts: string[] = [];
  for (let r = 0; r < matrix.length; r++) {
    const row = matrix[r];
    for (let c = 0; c < row.length; c++) {
      if (row[c]) {
        parts.push(`M${c} ${r}h1v1h-1z`);
      }
    }
  }
  return parts.join("");
}
