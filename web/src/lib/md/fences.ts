import { tokenizeLines } from '../filelines';
import { loadTokenizer } from '../highlight';
import { languageOfExtension } from '../language';
import { segmentClass, segmentVars } from '../tokens';

const ALIAS: Record<string, string> = { csharp: 'cs', typescript: 'ts', javascript: 'js', python: 'py', shell: 'sh', bash: 'sh', zsh: 'sh', yaml: 'yml', markdown: 'md', rust: 'rs', golang: 'go', kotlin: 'kt', ruby: 'rb' };

/**
 * Colours fenced code blocks with the same Shiki tokenizer the code views use. Blocks that carry change marks are left
 * plain (their words are marked). Safe: text goes in as text nodes, colours only as validated custom properties.
 */
export function highlightFences(root: HTMLElement, alive: () => boolean): void {
  for (const pre of Array.from(root.querySelectorAll<HTMLElement>('pre.md-code[data-lang]'))) {
    if (pre.dataset['done'] || pre.querySelector('ins, del')) continue;
    const lang = (pre.dataset['lang'] ?? '').toLowerCase();
    const language = languageOfExtension(ALIAS[lang] ?? lang);
    const code = pre.querySelector('code');
    if (!language || !code) continue;
    pre.dataset['done'] = '1';
    const lines = (code.textContent ?? '').split('\n');
    void loadTokenizer(language).then(
      (tokenize) => {
        if (!alive() || !code.isConnected) return;
        const toks = tokenizeLines(lines, language, tokenize);
        if (!toks) return;
        const frag = document.createDocumentFragment();
        toks.forEach((line, i) => {
          if (i > 0) frag.append('\n');
          for (const s of line) {
            const cls = segmentClass(s);
            if (!cls) {
              frag.append(s.text);
              continue;
            }
            const span = document.createElement('span');
            span.className = cls;
            for (const [k, v] of Object.entries(segmentVars(s) ?? {})) span.style.setProperty(k, v);
            span.textContent = s.text;
            frag.append(span);
          }
        });
        code.replaceChildren(frag);
      },
      () => undefined,
    );
  }
}
