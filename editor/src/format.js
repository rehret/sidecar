// Formatting commands behind the shortcuts and the formatting bar. Each is a CodeMirror command:
// it takes {state, dispatch} and only ever touches the selected text or lines.
import { EditorSelection } from "@codemirror/state";
import { syntaxTree } from "@codemirror/language";
import { insertNewlineContinueMarkupCommand } from "@codemirror/lang-markdown";

/** Enter: continues a list, and ends it on an empty item (CodeMirror's default spaces the list out first). */
export const continueList = insertNewlineContinueMarkupCommand({ nonTightLists: false });

// What can come before a line's own text: quote, list, checkbox and heading marks.
const LINE_MARKS = /^\s*(?:>\s?)*(?:[-*+]\s+(?:\[[ xX]\]\s+)?|\d+[.)]\s+)?(?:#{1,6}\s+)?/;

/** The innermost element of that type around [from, to], or null. */
export function enclosing(state, name, from, to = from) {
  for (const side of [1, -1]) {
    for (let node = syntaxTree(state).resolveInner(from, side); node; node = node.parent)
      if (node.name === name && node.from <= from && node.to >= to) return node;
  }
  return null;
}

/** Turns bold, italic, strikethrough or code on or off for the selection, or the word at the cursor. */
export const toggleInline = (name, mark) => ({ state, dispatch }) => {
  const { doc } = state;
  const spec = state.changeByRange((range) => {
    const around = enclosing(state, name, range.from, range.to);
    if (around) {
      const first = around.firstChild, last = around.lastChild;
      // At the end of the text: step out, so typing goes on without the formatting.
      if (range.empty && range.head === last.from) return { range: EditorSelection.cursor(last.to) };
      const changes = [{ from: first.from, to: first.to }, { from: last.from, to: last.to }];
      const set = state.changes(changes);
      return { changes, range: EditorSelection.range(set.mapPos(range.anchor), set.mapPos(range.head)) };
    }
    if (range.empty) {
      const word = state.wordAt(range.head);
      if (word) return { changes: [{ from: word.from, insert: mark }, { from: word.to, insert: mark }], range: EditorSelection.cursor(range.head + mark.length) };
      const start = Math.max(0, range.head - mark.length), end = range.head + mark.length;
      const longer = start > 0 && doc.sliceString(start - 1, start) === mark[0];
      if (doc.sliceString(start, range.head) === mark && doc.sliceString(range.head, end) === mark && !longer) // an empty pair this command just made
        return { changes: { from: start, to: end }, range: EditorSelection.cursor(start) };
      return { changes: { from: range.head, insert: mark + mark }, range: EditorSelection.cursor(end) };
    }
    // Marks can't span lines or touch spaces, so wrap each line's own text.
    const changes = [];
    for (let n = doc.lineAt(range.from).number; n <= doc.lineAt(range.to).number; n++) {
      const line = doc.line(n);
      let from = Math.max(range.from, line.from + LINE_MARKS.exec(line.text)[0].length);
      let to = Math.min(range.to, line.to);
      while (from < to && /\s/.test(doc.sliceString(from, from + 1))) from++;
      while (to > from && /\s/.test(doc.sliceString(to - 1, to))) to--;
      if (to > from) changes.push({ from, insert: mark }, { from: to, insert: mark });
    }
    if (!changes.length) return { range };
    const set = state.changes(changes);
    // Keep exactly the text selected, so the same command again undoes it.
    return { changes, range: EditorSelection.range(set.mapPos(changes[0].from, 1), set.mapPos(changes.at(-1).from, -1)) };
  });
  dispatch(state.update(spec, { scrollIntoView: true, userEvent: "input.format" }));
  return true;
};

export const toggleBold = toggleInline("StrongEmphasis", "**");
export const toggleItalic = toggleInline("Emphasis", "*");
export const toggleStrike = toggleInline("Strikethrough", "~~");
export const toggleCode = toggleInline("InlineCode", "`");

/** Wraps the selection (or the word at the cursor) as [text](address), with the part to type next selected. */
export const insertLink = ({ state, dispatch }) => {
  const range = state.selection.main;
  const existing = enclosing(state, "Link", range.from, range.to)?.getChild("URL");
  if (existing) {
    dispatch(state.update({ selection: { anchor: existing.from, head: existing.to }, scrollIntoView: true }));
    return true;
  }
  const { from, to } = range.empty ? state.wordAt(range.head) ?? range : range;
  const text = state.doc.sliceString(from, to);
  if (text.includes("\n")) return true;
  const isAddress = /^https?:\/\/\S+$/i.test(text);
  const insert = isAddress ? `[](${text})` : `[${text}](https://)`;
  const selection = isAddress || !text ? { anchor: from + 1 } : { anchor: from + text.length + 3, head: from + insert.length - 1 };
  dispatch(state.update({ changes: { from, to, insert }, selection, scrollIntoView: true, userEvent: "input.format" }));
  return true;
};

function changeLines({ state, dispatch }, edit) {
  const lines = new Map();
  for (const range of state.selection.ranges)
    for (let n = state.doc.lineAt(range.from).number; n <= state.doc.lineAt(range.to).number; n++) lines.set(n, state.doc.line(n));
  const all = [...lines.values()];
  const filled = all.filter((l) => l.text.trim());
  const changes = state.changes(edit(filled.length ? filled : all));
  // Text typed next belongs after a mark added at the cursor, hence the 1.
  dispatch(state.update({ changes, selection: state.selection.map(changes, 1), scrollIntoView: true, userEvent: "input.format" }));
  return true;
}

/** None, then levels 1 to 3, then none again. */
export const cycleHeading = (target) => changeLines(target, (lines) => {
  const level = /^(#{1,6})\s/.exec(lines[0].text)?.[1].length ?? 0;
  const next = level >= 3 ? "" : "#".repeat(level + 1) + " ";
  return lines.map((l) => ({ from: l.from, to: l.from + /^(?:#{1,6}\s+)?/.exec(l.text)[0].length, insert: next }));
});

const BULLET = /^\s*[-*+]\s+(?!\[[ xX]\]\s)/, TASK = /^\s*[-*+]\s+\[[ xX]\]\s+/;
const ANY_LIST = /^(\s*)(?:[-*+]\s+(?:\[[ xX]\]\s+)?|\d+[.)]\s+)?/;

const toggleList = (pattern, mark) => (target) => changeLines(target, (lines) => {
  const on = lines.every((l) => pattern.test(l.text));
  return lines.map((l) => {
    const [all, indent] = ANY_LIST.exec(l.text);
    return { from: l.from + indent.length, to: l.from + all.length, insert: on ? "" : mark };
  });
});

export const toggleBullets = toggleList(BULLET, "- ");
export const toggleTasks = toggleList(TASK, "- [ ] ");

export const toggleQuote = (target) => changeLines(target, (lines) => {
  const on = lines.every((l) => /^>/.test(l.text));
  return lines.map((l) => (on ? { from: l.from, to: l.from + /^>\s?/.exec(l.text)[0].length } : { from: l.from, insert: "> " }));
});
