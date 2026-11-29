/**
 * Deterministic, XSS-safe tokenizer and AST parser for Skyrim Scaleform book markup (BOOK:DESC / NOTE):
 * supports [pagebreak], <font face="" size="" color="">, <p align="">, <br>, <b>/<i>/<u>, <img src="img://...">,
 * illuminated drop-cap letters, and Bethesda engine tokens (<Alias=...>, <Global=...>, etc.).
 */

export interface SkyrimFontSpec {
  alias: string;
  label: string;
  cssClass: string;
  fontFamily: string;
  fontStyle?: 'italic' | 'normal';
  fontWeight?: number;
  letterSpacing?: string;
}

export interface BookTextStyle {
  fontAlias?: string;
  fontSizePx?: number;
  color?: string;
  bold?: boolean;
  italic?: boolean;
  underline?: boolean;
}

export type BookInlineNode =
  | { kind: 'text'; text: string; style: BookTextStyle }
  | { kind: 'token'; raw: string; style: BookTextStyle }
  | { kind: 'break' }
  | { kind: 'dropcap'; letter: string; src: string; width?: number; height?: number }
  | { kind: 'illustration'; src: string; width?: number; height?: number };

export interface BookBlockNode {
  align: 'left' | 'center' | 'right';
  inlines: BookInlineNode[];
}

export interface BookPageAst {
  pageNumber: number;
  blocks: BookBlockNode[];
  plainCharCount: number;
  estimatedLines: number;
  overflowRisk: 'ok' | 'tight' | 'overflow';
}

const FONT_REGISTRY: Record<string, SkyrimFontSpec> = {
  '$handwrittenfont': {
    alias: '$HandwrittenFont',
    label: 'Handwritten',
    cssClass: 'skyrim-font-handwritten',
    fontFamily: '"Segoe Script", "Brush Script MT", "Lucida Handwriting", Georgia, cursive',
    fontStyle: 'italic'
  },
  '$handwrittenbold': {
    alias: '$HandwrittenBold',
    label: 'Handwritten Bold',
    cssClass: 'skyrim-font-handwritten',
    fontFamily: '"Segoe Script", "Brush Script MT", Georgia, cursive',
    fontStyle: 'italic',
    fontWeight: 700
  },
  '$dragonfont': {
    alias: '$DragonFont',
    label: 'Dragon Script',
    cssClass: 'skyrim-font-runic',
    fontFamily: '"Palatino Linotype", "Book Antiqua", Georgia, serif',
    letterSpacing: '0.09em'
  },
  '$daedricfont': {
    alias: '$DaedricFont',
    label: 'Daedric Script',
    cssClass: 'skyrim-font-runic',
    fontFamily: '"Palatino Linotype", "Book Antiqua", Georgia, serif',
    letterSpacing: '0.08em',
    fontWeight: 600
  },
  '$falmerfont': {
    alias: '$FalmerFont',
    label: 'Falmer Script',
    cssClass: 'skyrim-font-runic',
    fontFamily: '"Palatino Linotype", Georgia, serif',
    fontStyle: 'italic',
    letterSpacing: '0.06em'
  },
  '$magescriptfont': {
    alias: '$MageScriptFont',
    label: 'Mage Script',
    cssClass: 'skyrim-font-handwritten',
    fontFamily: '"Segoe Script", "Palatino Linotype", Georgia, serif',
    fontStyle: 'italic'
  },
  '$skyrimbooks': {
    alias: '$SkyrimBooks',
    label: 'Skyrim Book Serif',
    cssClass: 'skyrim-font-serif',
    fontFamily: '"Palatino Linotype", "Book Antiqua", Georgia, "Times New Roman", serif'
  },
  '$skyrimbooks_unreadablefont': {
    alias: '$SkyrimBooks_UnreadableFont',
    label: 'Unreadable / Cipher',
    cssClass: 'skyrim-font-runic',
    fontFamily: '"Palatino Linotype", Georgia, serif',
    letterSpacing: '0.12em'
  },
  '$everywhereboldfont': {
    alias: '$EverywhereBoldFont',
    label: 'Everywhere Bold',
    cssClass: 'skyrim-font-sans',
    fontFamily: '"Segoe UI", Inter, sans-serif',
    fontWeight: 700
  },
  '$everywheremediumfont': {
    alias: '$EverywhereMediumFont',
    label: 'Everywhere Medium',
    cssClass: 'skyrim-font-sans',
    fontFamily: '"Segoe UI", Inter, sans-serif',
    fontWeight: 500
  },
  '$everywherefont': {
    alias: '$EverywhereFont',
    label: 'Everywhere UI',
    cssClass: 'skyrim-font-sans',
    fontFamily: '"Segoe UI", Inter, sans-serif'
  }
};

const DEFAULT_BOOK_FONT: SkyrimFontSpec = FONT_REGISTRY['$skyrimbooks'];

const ENGINE_TOKEN_RE = /<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur)>|\{\d+(?::[^}\r\n]+)?\}|%[-+#0]*\d*(?:\.\d+)?[sdfox]/gi;
const TAG_OR_TOKEN_RE = /(<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur)>|<\/?(?:font|p|br|b|i|u|strong|em|img)\b[^>]*\/?>)/gi;
const ATTR_RE = /([a-zA-Z_:][\w:.-]*)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+))/g;
const DROP_CAP_RE = /([A-Z])_letter\.(?:png|dds)$/i;

/** Resolves a Skyrim Scaleform font alias (e.g. $HandwrittenFont) into CSS styling metadata. */
export function resolveSkyrimFont(face?: string): SkyrimFontSpec {
  if (!face) return DEFAULT_BOOK_FONT;
  const key = face.trim().toLowerCase();
  if (FONT_REGISTRY[key]) return FONT_REGISTRY[key];
  return {
    alias: face.trim(),
    label: face.trim(),
    cssClass: 'skyrim-font-serif',
    fontFamily: DEFAULT_BOOK_FONT.fontFamily
  };
}

/** Returns true when a unit is a book/note or explicitly contains Skyrim book markup tags. */
export function isBookLikeUnit(recordSig?: string, subrecordSig?: string, sourceText?: string): boolean {
  if (recordSig === 'BOOK' && (subrecordSig === 'DESC' || subrecordSig === 'CNAM')) return true;
  if (recordSig === 'NOTE') return true;
  if (!sourceText) return false;
  return /\[pagebreak\]|<font\b|<img\b|<p\s+align=/i.test(sourceText);
}

function parseAttributes(rawTag: string): Record<string, string> {
  const attrs: Record<string, string> = {};
  ATTR_RE.lastIndex = 0;
  let m: RegExpExecArray | null;
  while ((m = ATTR_RE.exec(rawTag)) !== null) {
    attrs[m[1].toLowerCase()] = m[2] ?? m[3] ?? m[4] ?? '';
  }
  return attrs;
}

function sanitizeColor(raw?: string): string | undefined {
  if (!raw) return undefined;
  const trimmed = raw.trim();
  if (/^#[0-9a-f]{3,6}$/i.test(trimmed)) return trimmed;
  if (/^0x([0-9a-f]{6})$/i.test(trimmed)) return `#${trimmed.slice(2)}`;
  if (/^[a-z]{3,16}$/i.test(trimmed)) return trimmed;
  return undefined;
}

function scaleSkyrimFontSize(rawSize?: string): number | undefined {
  if (!rawSize) return undefined;
  const parsed = Number.parseFloat(rawSize);
  if (!Number.isFinite(parsed) || parsed <= 0) return undefined;
  // Skyrim default book size is ~20–24pt in 1080p Scaleform; map gracefully to 11–26px preview scale
  return Math.round(Math.min(26, Math.max(11, parsed * 0.72)));
}

function pushPlainTextWithTokens(target: BookInlineNode[], rawText: string, style: BookTextStyle): void {
  if (!rawText) return;
  const lines = rawText.replace(/\r\n/g, '\n').split('\n');
  lines.forEach((line, lineIdx) => {
    if (lineIdx > 0) target.push({ kind: 'break' });
    if (!line) return;

    ENGINE_TOKEN_RE.lastIndex = 0;
    let cursor = 0;
    let m: RegExpExecArray | null;
    while ((m = ENGINE_TOKEN_RE.exec(line)) !== null) {
      if (m.index > cursor) {
        target.push({ kind: 'text', text: line.slice(cursor, m.index), style: { ...style } });
      }
      target.push({ kind: 'token', raw: m[0], style: { ...style } });
      cursor = m.index + m[0].length;
    }
    if (cursor < line.length) {
      target.push({ kind: 'text', text: line.slice(cursor), style: { ...style } });
    }
  });
}

function parseSinglePage(rawPage: string, pageNumber: number): BookPageAst {
  const blocks: BookBlockNode[] = [];
  let currentBlock: BookBlockNode = { align: 'left', inlines: [] };
  const styleStack: BookTextStyle[] = [{}];

  const flushBlock = (nextAlign: 'left' | 'center' | 'right' = 'left') => {
    if (currentBlock.inlines.length > 0) {
      blocks.push(currentBlock);
    }
    currentBlock = { align: nextAlign, inlines: [] };
  };

  const currentStyle = (): BookTextStyle => styleStack[styleStack.length - 1];

  TAG_OR_TOKEN_RE.lastIndex = 0;
  let cursor = 0;
  let m: RegExpExecArray | null;
  while ((m = TAG_OR_TOKEN_RE.exec(rawPage)) !== null) {
    if (m.index > cursor) {
      pushPlainTextWithTokens(currentBlock.inlines, rawPage.slice(cursor, m.index), currentStyle());
    }

    const piece = m[0];
    cursor = m.index + piece.length;

    if (/^<(?:Alias|Global|Token)|^<(?:mag|dur|bur)>$/i.test(piece)) {
      currentBlock.inlines.push({ kind: 'token', raw: piece, style: { ...currentStyle() } });
      continue;
    }

    const tagNameMatch = /^<\/?([a-z]+)/i.exec(piece);
    if (!tagNameMatch) continue;
    const tag = tagNameMatch[1].toLowerCase();
    const isClosing = piece.startsWith('</');

    if (tag === 'br') {
      currentBlock.inlines.push({ kind: 'break' });
    } else if (tag === 'p') {
      if (isClosing) {
        flushBlock('left');
      } else {
        const attrs = parseAttributes(piece);
        const rawAlign = (attrs.align || 'left').toLowerCase();
        const align: 'left' | 'center' | 'right' =
          rawAlign === 'center' ? 'center' : rawAlign === 'right' ? 'right' : 'left';
        flushBlock(align);
      }
    } else if (tag === 'font') {
      if (isClosing) {
        if (styleStack.length > 1) styleStack.pop();
      } else {
        const attrs = parseAttributes(piece);
        const prev = currentStyle();
        styleStack.push({
          ...prev,
          fontAlias: attrs.face || prev.fontAlias,
          fontSizePx: scaleSkyrimFontSize(attrs.size) ?? prev.fontSizePx,
          color: sanitizeColor(attrs.color) ?? prev.color
        });
      }
    } else if (tag === 'b' || tag === 'strong') {
      if (isClosing) { if (styleStack.length > 1) styleStack.pop(); }
      else styleStack.push({ ...currentStyle(), bold: true });
    } else if (tag === 'i' || tag === 'em') {
      if (isClosing) { if (styleStack.length > 1) styleStack.pop(); }
      else styleStack.push({ ...currentStyle(), italic: true });
    } else if (tag === 'u') {
      if (isClosing) { if (styleStack.length > 1) styleStack.pop(); }
      else styleStack.push({ ...currentStyle(), underline: true });
    } else if (tag === 'img' && !isClosing) {
      const attrs = parseAttributes(piece);
      const src = attrs.src || 'img://unknown';
      const width = attrs.width ? Number.parseInt(attrs.width, 10) || undefined : undefined;
      const height = attrs.height ? Number.parseInt(attrs.height, 10) || undefined : undefined;
      const dropMatch = DROP_CAP_RE.exec(src);
      if (dropMatch) {
        currentBlock.inlines.push({ kind: 'dropcap', letter: dropMatch[1].toUpperCase(), src, width, height });
      } else {
        currentBlock.inlines.push({ kind: 'illustration', src, width, height });
      }
    }
  }

  if (cursor < rawPage.length) {
    pushPlainTextWithTokens(currentBlock.inlines, rawPage.slice(cursor), currentStyle());
  }
  flushBlock('left');

  // Compute plain text length & estimated rendered lines (Skyrim book page ~36 chars/line, ~21 lines max)
  let plainCharCount = 0;
  let estimatedLines = 0;
  for (const blk of blocks) {
    let lineChars = 0;
    for (const node of blk.inlines) {
      if (node.kind === 'text') {
        plainCharCount += node.text.length;
        lineChars += node.text.length;
      } else if (node.kind === 'token') {
        plainCharCount += node.raw.length;
        lineChars += node.raw.length;
      } else if (node.kind === 'break') {
        estimatedLines += Math.max(1, Math.ceil(lineChars / 38));
        lineChars = 0;
      } else if (node.kind === 'illustration') {
        estimatedLines += Math.max(3, Math.round((node.height ?? 120) / 24));
      } else if (node.kind === 'dropcap') {
        plainCharCount += 1;
      }
    }
    estimatedLines += Math.max(1, Math.ceil(lineChars / 38));
  }

  const overflowRisk: 'ok' | 'tight' | 'overflow' =
    estimatedLines > 23 || plainCharCount > 920 ? 'overflow'
      : estimatedLines > 19 || plainCharCount > 740 ? 'tight' : 'ok';

  return { pageNumber, blocks, plainCharCount, estimatedLines, overflowRisk };
}

/** Parses Skyrim book/note text into structured pages split by [pagebreak]. */
export function parseSkyrimBook(rawText: string): BookPageAst[] {
  const safe = rawText ?? '';
  const rawPages = safe.split(/\[pagebreak\]/gi);
  return rawPages.map((raw, idx) => parseSinglePage(raw, idx + 1));
}
