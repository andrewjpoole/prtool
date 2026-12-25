import { describe, expect, it } from 'vitest';
import { grammarLoaders, loadTokenizer } from './highlight';
import { LANGUAGE_IDS, MAPPED_EXTENSIONS, languageOfExtension } from './language';

describe('shiki grammars', () => {
  it('every mapped extension points at a known language id with a loader', () => {
    for (const ext of MAPPED_EXTENSIONS) {
      const id = languageOfExtension(ext);
      expect(id, ext).toBeDefined();
      expect(LANGUAGE_IDS).toContain(id);
    }
    expect(Object.keys(grammarLoaders).sort()).toEqual([...LANGUAGE_IDS].sort());
  });

  it.each([...LANGUAGE_IDS])('loads the %s grammar and tokenises with the JavaScript engine', async (id) => {
    const tokenize = await loadTokenizer(id);
    const lines = tokenize('a b\n\nc', id);
    expect(lines).toHaveLength(3);
    expect(lines.map((l) => l.map((t) => t.content).join(''))).toEqual(['a b', '', 'c']);
  }, 30_000);

  it('colours C# doc comments as comments and types differently from plain identifiers', async () => {
    const tokenize = await loadTokenizer('csharp');
    const lines = tokenize('/// <summary>Finds it.</summary>\npublic List<Widget> Run() => new List<Widget>();', 'csharp');
    const light = (i: number) => lines[i]!.map((t) => [t.content, t.variants['light']?.color] as const);
    const doc = light(0);
    const comment = doc.find(([c]) => c.includes('Finds'))![1];
    expect(doc.find(([c]) => c.includes('///'))![1]).toBe(comment);
    expect(light(1).find(([c]) => c === 'public')![1]).not.toBe(comment);
    const list = light(1).find(([c]) => c === 'List')?.[1];
    const run = light(1).find(([c]) => c === 'Run')?.[1];
    expect(list).toBeDefined();
    expect(list).not.toBe('#24292f');
    expect(run).toBeDefined();
  }, 30_000);
});
