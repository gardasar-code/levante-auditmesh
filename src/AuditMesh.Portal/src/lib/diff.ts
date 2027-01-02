export type DiffLine = Readonly<{ kind: 'added' | 'removed' | 'same' | 'head'; text: string }>;

const hunk = /^@@ -\d+(?:,(\d+))? \+\d+(?:,(\d+))? @@/;

/** Lines of a unified diff. A removed line that begins with "-- " looks like the name of a file, so the numbers of the hunk decide. */
export function readDiff(diff: string): DiffLine[] {
  const lines = diff.split('\n');
  if (lines.at(-1) === '') {
    lines.pop();
  }

  let before = 0;
  let after = 0;
  return lines.map((text) => {
    const begins = before + after === 0 ? hunk.exec(text) : null;
    if (begins) {
      before = Number(begins[1] ?? 1);
      after = Number(begins[2] ?? 1);
      return { kind: 'head', text };
    }

    const inside = before + after > 0;
    if (text.startsWith('+') && (inside || !text.startsWith('+++ '))) {
      after = Math.max(0, after - 1);
      return { kind: 'added', text };
    }

    if (text.startsWith('-') && (inside || !text.startsWith('--- '))) {
      before = Math.max(0, before - 1);
      return { kind: 'removed', text };
    }

    if (inside && !text.startsWith('\\')) {
      before = Math.max(0, before - 1);
      after = Math.max(0, after - 1);
      return { kind: 'same', text };
    }

    return { kind: 'head', text };
  });
}
