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

// Text Markdown reads literally, where marks would show up as characters or break the element.
const LITERAL = ["FencedCode", "CodeBlock", "InlineCode", "HorizontalRule", "URL", "Autolink", "LinkReference", "HeaderMark"];
const isLiteral = (state, from, to = from) =>
  LITERAL.some((name) => enclosing(state, name, from, to)) || (state.doc.sliceString(from, to).includes("|") && enclosing(state, "Table", from) !== null);

function elementsIn(state, names, from, to) {
  const found = [];
  syntaxTree(state).iterate({ from, to, enter: (n) => { if (names.includes(n.name) && n.from < to && n.to > from) found.push(n.node); } });
  return found;
}

const withoutMarks = (node) => [{ from: node.firstChild.from, to: node.firstChild.to }, { from: node.lastChild.from, to: node.lastChild.to }];

/** Each selected line's own text, without its line marks or outer spaces: inline marks can't span lines or touch spaces. */
function selectedText({ doc }, range) {
  const parts = [];
  for (let n = doc.lineAt(range.from).number; n <= doc.lineAt(range.to).number; n++) {
    const line = doc.line(n);
    let from = Math.max(range.from, line.from + LINE_MARKS.exec(line.text)[0].length);
    let to = Math.min(range.to, line.to);
    while (from < to && /\s/.test(doc.sliceString(from, from + 1))) from++;
    while (to > from && /\s/.test(doc.sliceString(to - 1, to))) to--;
    if (to > from) parts.push({ from, to });
  }
  return parts;
}

/** Turns bold, italic, strikethrough or code on or off for the selection, or the word at the cursor. */
export const toggleInline = (name, mark) => ({ state, dispatch }) => {
  const atCursor = (range) => {
    const { doc } = state, { head } = range;
    const around = enclosing(state, name, head);
    if (around) {
      // At the end of the text: step out, so typing goes on without the formatting.
      if (head === around.lastChild.from) return { range: EditorSelection.cursor(around.to) };
      const changes = withoutMarks(around);
      return { changes, range: EditorSelection.cursor(state.changes(changes).mapPos(head)) };
    }
    const start = Math.max(0, head - mark.length), end = head + mark.length;
    const longer = start > 0 && doc.sliceString(start - 1, start) === mark[0];
    if (doc.sliceString(start, head) === mark && doc.sliceString(head, end) === mark && !longer) // an empty pair this command just made
      return { changes: { from: start, to: end }, range: EditorSelection.cursor(start) };
    if (isLiteral(state, head)) return { range };
    const word = state.wordAt(head) ?? { from: head, to: head };
    return { changes: [{ from: word.from, insert: mark }, { from: word.to, insert: mark }], range: EditorSelection.cursor(end) };
  };
  const overSelection = (range) => {
    const parts = selectedText(state, range)
      .map((part) => ({ ...part, on: enclosing(state, name, part.from, part.to) }))
      .filter((part) => part.on || !isLiteral(state, part.from, part.to));
    if (!parts.length) return { range };
    const changes = [];
    if (parts.every((part) => part.on)) for (const part of parts) changes.push(...withoutMarks(part.on));
    else for (const part of parts.filter((p) => !p.on)) {
      // Take in any text that already has this formatting, so marks never nest or cross.
      const inside = elementsIn(state, [name], part.from, part.to);
      changes.push({ from: Math.min(part.from, ...inside.map((n) => n.from)), insert: mark });
      for (const node of inside) changes.push(...withoutMarks(node));
      changes.push({ from: Math.max(part.to, ...inside.map((n) => n.to)), insert: mark });
    }
    // Keep the same text selected, so the same command again undoes it.
    const set = state.changes(changes);
    return { changes, range: EditorSelection.range(set.mapPos(parts[0].from, 1), set.mapPos(parts.at(-1).to, -1)) };
  };
  const spec = state.changeByRange((range) => (range.empty ? atCursor(range) : overSelection(range)));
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
  const apply = (from, to, insert, anchor, head = anchor) => {
    dispatch(state.update({ changes: { from, to, insert }, selection: { anchor, head }, scrollIntoView: true, userEvent: "input.format" }));
    return true;
  };
  const address = (enclosing(state, "Link", range.from, range.to) ?? enclosing(state, "Image", range.from, range.to))?.getChild("URL");
  if (address) {
    dispatch(state.update({ selection: { anchor: address.from, head: address.to }, scrollIntoView: true }));
    return true;
  }
  // A bare address becomes the link's target, ready for its text.
  const bare = enclosing(state, "Autolink", range.from, range.to) ?? enclosing(state, "URL", range.from, range.to);
  if (bare) return apply(bare.from, bare.to, `[](${state.doc.sliceString(bare.from, bare.to).replace(/^<|>$/g, "")})`, bare.from + 1);

  const { from, to } = range.empty ? state.wordAt(range.head) ?? range : range;
  const text = state.doc.sliceString(from, to);
  if (text.includes("\n") || isLiteral(state, from, to) || elementsIn(state, ["Link", "Image", "URL"], from, to).length) return true;
  if (/^https?:\/\/\S+$/i.test(text)) return apply(from, to, `[](${text})`, from + 1);
  const insert = `[${text}](https://)`;
  return text ? apply(from, to, insert, from + text.length + 3, from + insert.length - 1) : apply(from, to, insert, from + 1);
};

const QUOTE = /^\s*(?:>\s?)*\s*/, LIST = /^(?:(?:[-*+]|\d+[.)])\s+(?:\[[ xX]\]\s+)?)?/;

/** Edits the selected lines: each comes with where its text starts after any quote marks, its list mark, and the rest. */
function changeLines({ state, dispatch }, edit, { skipLiteral = true } = {}) {
  const lines = new Map();
  for (const range of state.selection.ranges)
    for (let n = state.doc.lineAt(range.from).number; n <= state.doc.lineAt(range.to).number; n++) {
      const line = state.doc.line(n);
      if (n > state.doc.lineAt(range.from).number && range.to === line.from) continue; // the selection only reaches this line's start
      if (skipLiteral && ["FencedCode", "CodeBlock", "HorizontalRule", "Table"].some((name) => line.length && enclosing(state, name, line.from, line.to))) continue;
      const quote = QUOTE.exec(line.text)[0], list = LIST.exec(line.text.slice(quote.length))[0];
      lines.set(n, { from: line.from, text: line.text, at: line.from + quote.length, list, rest: line.text.slice(quote.length + list.length) });
    }
  const all = [...lines.values()];
  const filled = all.filter((l) => l.text.trim());
  if (!all.length) return true;
  const changes = state.changes(edit(filled.length ? filled : all));
  // Text typed next belongs after a mark added at the cursor, hence the 1.
  dispatch(state.update({ changes, selection: state.selection.map(changes, 1), scrollIntoView: true, userEvent: "input.format" }));
  return true;
}

/** None, then levels 1 to 3, then none again. Checklist items can't hold headings, so they're left alone. */
export const cycleHeading = (target) => changeLines(target, (all) => {
  const lines = all.filter((l) => !l.list.includes("["));
  const level = /^(#{1,6})\s/.exec(lines[0]?.rest ?? "")?.[1].length ?? 0;
  const insert = level >= 3 ? "" : "#".repeat(level + 1) + " ";
  return lines.map((l) => ({ from: l.at + l.list.length, to: l.at + l.list.length + /^(?:#{1,6}\s+)?/.exec(l.rest)[0].length, insert }));
});

const toggleList = (pattern, mark) => (target) => changeLines(target, (lines) => {
  const insert = lines.every((l) => pattern.test(l.list)) ? "" : mark;
  return lines.map((l) => ({ from: l.at, to: l.at + l.list.length, insert }));
});

export const toggleBullets = toggleList(/^[-*+]\s+$/, "- ");
export const toggleTasks = toggleList(/^[-*+]\s+\[[ xX]\]\s+$/, "- [ ] ");

export const toggleQuote = (target) => changeLines(target, (lines) => {
  const on = lines.every((l) => /^>/.test(l.text));
  return lines.map((l) => (on ? { from: l.from, to: l.from + /^>\s?/.exec(l.text)[0].length } : { from: l.from, insert: "> " }));
}, { skipLiteral: false });
