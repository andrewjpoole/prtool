import { MAX_HIGHLIGHT_LINE_LENGTH, MAX_HIGHLIGHT_LINES } from './hunk';
import type { LanguageId } from './language';
import { toSegments, type ThemedLike, type TokenLine } from './tokens';

export type TokenizeFn = (code: string, language: LanguageId) => ThemedLike[][];

/** Whether a block of file lines is worth highlighting (same limits as diff hunks). */
export function canHighlightLines(lines: readonly string[]): boolean {
  return lines.length > 0 && lines.length <= MAX_HIGHLIGHT_LINES && lines.every((l) => l.length <= MAX_HIGHLIGHT_LINE_LENGTH);
}

/** Tokenises consecutive file lines as one stream; null (plain text) when the tokenizer's line count does not match. Pure given the tokenizer. */
export function tokenizeLines(lines: readonly string[], language: LanguageId, tokenize: TokenizeFn): TokenLine[] | null {
  if (!canHighlightLines(lines)) return null;
  const tokens = tokenize(lines.join('\n'), language).map(toSegments);
  return tokens.length === lines.length ? tokens : null;
}
