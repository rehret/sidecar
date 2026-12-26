// Links between notes, reference cards and goals: [[Name]], [[Name#Heading]] or [[Name|shown text]].
// C# sends what can be linked to with window.sidecar.targets([{name, text, kind, headings}]): "text" is what
// goes between the brackets. What a link means is decided there (Core/Notes/NoteTargets.cs); here it only
// has to be known whether there's anything by that name.
import { Facet, StateEffect, StateField } from "@codemirror/state";
import { syntaxTree } from "@codemirror/language";
import { startCompletion } from "@codemirror/autocomplete";

const LINK = /\[\[([^\[\]\n]+)\]\]/g;
const CODE = ["InlineCode", "FencedCode", "CodeBlock"];
const KINDS = { note: "Note", card: "Reference", goal: "Goal" };

const key = (name) => name.replace(/[\[\]|]/g, " ").trim().replace(/\s+/g, " ").toUpperCase();

// Names as they're looked for: also with the kind before them, and a note by what Windows made of its title.
const PREFIX = { note: "", card: "reference/", goal: "goals/" };
const fileName = (name) => name.trim().replace(/[<>:"/\\|?*]/g, "_").replace(/[. ]+$/, "");

/** False where [[...]] is only text, as in a reference card's text. */
export const noteLinksOn = Facet.define({ combine: (values) => values.every((on) => on) });

/** Gives the editor what can be linked to. */
export const setTargets = StateEffect.define();

const index = (list) => ({ list, keys: new Map(list.flatMap((t) => [[key(t.text), t], [key(t.name), t], [key(PREFIX[t.kind] + t.name), t]]).reverse()) });

export const targets = StateField.define({
  create: () => index([]),
  update: (value, tr) => tr.effects.reduce((now, e) => (e.is(setTargets) ? index(e.value) : now), value),
});

function isCode(state, pos) {
  for (let node = syntaxTree(state).resolveInner(pos, 1); node; node = node.parent) if (CODE.includes(node.name)) return true;
  return false;
}

/** The links between two positions: {from, to} with the brackets, {text} as C# takes it, {shownFrom, shownTo} of what's read. */
export function noteLinksIn(state, from, to) {
  if (!state.facet(noteLinksOn)) return [];
  const found = [];
  const { doc } = state;
  for (let n = doc.lineAt(from).number; n <= doc.lineAt(to).number; n++) {
    const line = doc.line(n);
    for (const m of line.text.matchAll(LINK)) {
      const at = line.from + m.index, bar = m[1].indexOf("|");
      const text = (bar < 0 ? m[1] : m[1].slice(0, bar)).trim();
      if (!text || isCode(state, at + 2)) continue;
      const end = at + m[0].length;
      const hasShown = bar >= 0 && m[1].slice(bar + 1).trim() !== "";
      found.push({ from: at, to: end, text, shownFrom: hasShown ? at + 2 + bar + 1 : at + 2, shownTo: end - 2 });
    }
  }
  return found;
}

export const noteLinkAt = (state, pos) => noteLinksIn(state, pos, pos).find((l) => l.from <= pos && l.to >= pos)?.text ?? null;

/** What a link's text leads to, or null. A heading in the note itself has no target but is fine. */
function targetOf({ keys }, text) {
  const called = (name) => keys.get(key(name)) ?? ((t) => (t?.kind === "note" ? t : undefined))(keys.get(key(fileName(name))));
  const whole = called(text);
  if (whole) return whole;
  for (let at = text.lastIndexOf("#"); at > 0; at = text.lastIndexOf("#", at - 1)) {
    const named = called(text.slice(0, at));
    if (named) return named;
  }
  return null;
}

export const isKnown = (state, text) => text.startsWith("#") || targetOf(state.field(targets, false) ?? index([]), text) !== null;

function insert(text) {
  return (view, _, from, to) => {
    // Inside a link that's there already, the rest of the old name goes; a heading or shown text after it stays.
    const rest = /^([^\[\]|#]*)[^\[\]]*\]\]/.exec(view.state.sliceDoc(to, view.state.doc.lineAt(to).to));
    if (rest) to += rest[1].length;
    const closed = view.state.sliceDoc(to, to + 2) === "]]";
    view.dispatch({ changes: { from, to, insert: rest ? text : text + "]]" }, selection: { anchor: from + text.length + (closed || !rest ? 2 : 0) }, userEvent: "input.complete" });
  };
}

/** Offers everything by name after "[[", and a note's headings after "[[Name#". */
export function completeNoteLink(context) {
  if (!context.state.facet(noteLinksOn)) return null;
  const typed = context.matchBefore(/\[\[[^\[\]\n|]*$/);
  if (!typed || isCode(context.state, typed.from)) return null;
  const all = context.state.field(targets, false) ?? index([]);
  const text = typed.text.slice(2), hash = text.lastIndexOf("#");
  if (hash > 0) {
    const note = all.keys.get(key(text.slice(0, hash)));
    if (note?.headings?.length)
      return { from: typed.from + 2 + hash + 1, options: note.headings.map((h) => ({ label: h, detail: "Heading", apply: insert(h.replace(/[\[\]|]/g, " ").trim()) })), validFor: /^[^\[\]\n|#]*$/ };
  }
  return { from: typed.from + 2, options: all.list.filter((t) => !t.hidden).map((t) => ({ label: t.name, detail: KINDS[t.kind], apply: insert(t.text) })), validFor: /^[^\[\]\n|#]*$/ };
}

/** Makes the selected text a link, or starts one and shows what it can lead to. */
export function insertNoteLink(view) {
  if (!view.state.facet(noteLinksOn)) return false;
  const { from, to } = view.state.selection.main;
  const selected = view.state.sliceDoc(from, to);
  if (/[\[\]\n]/.test(selected)) return false;
  view.dispatch({ changes: { from, to, insert: selected ? `[[${selected}]]` : "[[" }, selection: { anchor: from + 2 + selected.length + (selected ? 2 : 0) }, userEvent: "input" });
  if (!selected) startCompletion(view);
  return true;
}
