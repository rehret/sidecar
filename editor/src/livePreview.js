// Obsidian-style live preview: Markdown marks are hidden and their text styled, except
// on the lines the cursor or selection is on. Pictures are drawn in place of their links, and after them on those lines. Bullets and checkboxes stay drawn even there, so a
// checkbox can be clicked, until the cursor is at the mark itself. Nothing shows as marks while
// the editor isn't focused. The document text is never
// changed, apart from a checkbox click, which toggles "[ ]" and "[x]".
import { syntaxTree } from "@codemirror/language";
import { Decoration, EditorView, ViewPlugin, WidgetType } from "@codemirror/view";
import { isKnown, noteLinksIn, targets } from "./noteLinks.js";
import { PictureWidget, pictureAddress } from "./pictures.js";

const hide = Decoration.replace({});
const lineDeco = Object.fromEntries(
  ["h1", "h2", "h3", "h4", "h5", "h6", "quote", "codeblock", "codefirst", "codelast", "table"].map((n) => [n, Decoration.line({ class: `cm-lp-${n}` })]),
);
const inline = {
  Emphasis: { cls: "cm-lp-em", mark: "EmphasisMark" },
  StrongEmphasis: { cls: "cm-lp-strong", mark: "EmphasisMark" },
  InlineCode: { cls: "cm-lp-code", mark: "CodeMark" },
  Strikethrough: { cls: "cm-lp-strike", mark: "StrikethroughMark" },
};

class SpanWidget extends WidgetType {
  constructor(cls, text) { super(); this.cls = cls; this.text = text; }
  eq(other) { return other.cls === this.cls; }
  toDOM() {
    const span = document.createElement("span");
    span.className = this.cls;
    span.textContent = this.text;
    return span;
  }
  ignoreEvent() { return false; }
}
const bullet = new SpanWidget("cm-lp-bullet", "•");
const rule = new SpanWidget("cm-lp-rule", "");

class CheckboxWidget extends WidgetType {
  constructor(checked, pos) { super(); this.checked = checked; this.pos = pos; }
  eq(other) { return other.checked === this.checked && other.pos === this.pos; }
  toDOM(view) {
    const box = document.createElement("input");
    box.type = "checkbox";
    box.className = "cm-lp-task";
    box.checked = this.checked;
    box.addEventListener("mousedown", (e) => {
      e.preventDefault();
      if (e.button !== 0) return;
      // The task marker is "[ ]" or "[x]"; only the middle character changes.
      if (!view.state.readOnly) view.dispatch({ changes: { from: this.pos + 1, to: this.pos + 2, insert: this.checked ? " " : "x" } });
    });
    // The box is redrawn from the text, so the browser's own toggle must not run as well.
    box.addEventListener("click", (e) => e.preventDefault());
    return box;
  }
  ignoreEvent() { return true; }
}

/** The decorations for the given ranges. Takes plain values so it can be tested without a browser. */
export function buildDecorations(state, visibleRanges, focused) {
  const cursors = focused ? state.selection.ranges.filter((r) => r.empty).map((r) => r.head) : [];
  const cursorIn = (from, to) => cursors.some((c) => c >= from && c <= to);
  const { doc } = state;
  const selected = focused ? state.selection.ranges.map((r) => ({ from: doc.lineAt(r.from).from, to: doc.lineAt(r.to).to })) : [];
  const onSelectedLine = (from, to) => selected.some((l) => from <= l.to && to >= l.from);
  const decos = [];
  const hideRange = (from, to) => { if (to > from && doc.lineAt(from).number === doc.lineAt(to).number) decos.push(hide.range(from, to)); };
  // CodeMirror throws on an empty mark, which an empty link or checkbox would otherwise produce.
  const style = (cls, from, to) => { if (to > from) decos.push(Decoration.mark({ class: cls }).range(from, to)); };
  const widget = (w, from, to) => decos.push(Decoration.replace({ widget: w }).range(from, to));
  const withSpace = (to) => (doc.sliceString(to, to + 1) === " " ? to + 1 : to);

  for (const { from, to } of visibleRanges) {
    const styleLines = (node, name) => {
      const last = doc.lineAt(Math.min(node.to, to)).number;
      for (let n = doc.lineAt(Math.max(node.from, from)).number; n <= last; n++) decos.push(lineDeco[name].range(doc.line(n).from));
    };
    syntaxTree(state).iterate({
      from, to,
      enter: (node) => {
        const name = node.name;
        const heading = /^(?:ATX|Setext)Heading(\d)$/.exec(name);
        if (heading) { styleLines(node, `h${heading[1]}`); return; }
        if (name === "HeaderMark") {
          const isOpening = node.node.parent.name.startsWith("ATX") && node.from === node.node.parent.from;
          // Only the opening "## " is hidden; closing marks and "===" underlines are dimmed.
          if (!isOpening || onSelectedLine(node.from, node.to)) style("cm-lp-mark", node.from, node.to);
          else hideRange(node.from, withSpace(node.to));
          return;
        }
        if (inline[name]) {
          const { cls, mark } = inline[name];
          style(cls, node.from, node.to);
          for (const child of node.node.getChildren(mark)) {
            if (onSelectedLine(child.from, child.to)) style("cm-lp-mark", child.from, child.to);
            else hideRange(child.from, child.to);
          }
          return;
        }
        if (name === "Link") {
          const marks = node.node.getChildren("LinkMark");
          if (marks.length < 2 || !node.node.getChild("URL")) return;
          // [text](url): style the text; off the selected lines, hide the brackets and the url.
          style("cm-lp-link", marks[0].to, marks[1].from);
          if (onSelectedLine(node.from, node.to)) {
            style("cm-lp-mark", marks[0].from, marks[0].to);
            style("cm-lp-mark", marks[1].from, node.to);
          } else if (marks[1].from > marks[0].to) {
            hideRange(marks[0].from, marks[0].to);
            hideRange(marks[1].from, node.to);
          }
          return;
        }
        if (name === "Image") {
          const url = node.node.getChild("URL");
          const src = url ? pictureAddress(state, doc.sliceString(url.from, url.to)) : null;
          if (!src || doc.lineAt(node.from).number !== doc.lineAt(node.to).number) return;
          const picture = new PictureWidget(src);
          if (onSelectedLine(node.from, node.to)) {
            style("cm-lp-mark", node.from, node.to);
            decos.push(Decoration.widget({ widget: picture, side: 1 }).range(node.to));
          } else widget(picture, node.from, node.to);
          return false;
        }
        if (name === "URL") {
          // A bare address; the one inside [text](url) is handled with its link.
          if (!["Link", "Image", "LinkReference"].includes(node.node.parent?.name)) style("cm-lp-link", node.from, node.to);
          return;
        }
        if (name === "ListMark") {
          const task = node.node.parent?.getChild("Task")?.getChild("TaskMarker");
          if (task) {
            if (!cursorIn(node.from, task.to)) hideRange(node.from, withSpace(node.to));
          } else if (!"-*+".includes(doc.sliceString(node.from, node.to))) style("cm-lp-mark", node.from, node.to);
          else if (!cursorIn(node.from, node.to)) widget(bullet, node.from, node.to);
          return;
        }
        if (name === "TaskMarker") {
          const mark = node.node.parent?.parent?.getChild("ListMark");
          const checked = /x/i.test(doc.sliceString(node.from, node.to));
          if (!cursorIn(mark?.from ?? node.from, node.to)) widget(new CheckboxWidget(checked, node.from), node.from, node.to);
          if (checked) style("cm-lp-done", withSpace(node.to), doc.lineAt(node.to).to);
          return;
        }
        if (name === "Blockquote") { styleLines(node, "quote"); return; }
        if (name === "QuoteMark") {
          if (onSelectedLine(node.from, node.to)) style("cm-lp-mark", node.from, node.to);
          else hideRange(node.from, withSpace(node.to));
          return;
        }
        if (name === "HorizontalRule") {
          if (!onSelectedLine(node.from, node.to)) widget(rule, node.from, node.to);
          return;
        }
        if (name === "FencedCode" || name === "CodeBlock") {
          styleLines(node, "codeblock");
          decos.push(lineDeco.codefirst.range(doc.lineAt(node.from).from), lineDeco.codelast.range(doc.lineAt(node.to).from));
          // Fences are dimmed, not hidden: hiding them would move the lines below.
          for (const child of [...node.node.getChildren("CodeMark"), ...node.node.getChildren("CodeInfo")]) style("cm-lp-mark", child.from, child.to);
          return false;
        }
        if (name === "Table") styleLines(node, "table");
      },
    });
    for (const link of noteLinksIn(state, from, to)) {
      style(isKnown(state, link.text) ? "cm-lp-link" : "cm-lp-link cm-lp-missing", link.shownFrom, link.shownTo);
      if (onSelectedLine(link.from, link.to)) {
        style("cm-lp-mark", link.from, link.shownFrom);
        style("cm-lp-mark", link.shownTo, link.to);
      } else {
        hideRange(link.from, link.shownFrom);
        hideRange(link.shownTo, link.to);
      }
    }
  }
  return Decoration.set(decos, true);
}

/** The web address of the link at a position, or null. */
export function linkAt(state, pos) {
  for (const side of [1, -1]) {
    for (let node = syntaxTree(state).resolveInner(pos, side); node; node = node.parent) {
      const url = node.name === "URL" ? node : node.name === "Link" || node.name === "Autolink" ? node.getChild("URL") : null;
      if (!url) continue;
      let text = state.doc.sliceString(url.from, url.to).replace(/^<|>$/g, "");
      if (/^www\./i.test(text)) text = "https://" + text;
      return /^https?:\/\//i.test(text) ? text : null;
    }
  }
  return null;
}

export const livePreview = ViewPlugin.fromClass(
  class {
    constructor(view) { this.decorations = buildDecorations(view.state, view.visibleRanges, view.hasFocus); }
    update(update) {
      // A long note is parsed in the background, so a new tree can arrive without any edit.
      if (update.docChanged || update.viewportChanged || update.selectionSet || update.focusChanged
        || syntaxTree(update.startState) !== syntaxTree(update.state)
        || update.startState.field(targets, false) !== update.state.field(targets, false))
        this.decorations = buildDecorations(update.state, update.view.visibleRanges, update.view.hasFocus);
    }
  },
  { decorations: (v) => v.decorations },
);

export const livePreviewTheme = EditorView.baseTheme({
  ".cm-lp-h1": { fontSize: "1.55em", fontWeight: "650", lineHeight: "1.35" },
  ".cm-lp-h2": { fontSize: "1.3em", fontWeight: "650", lineHeight: "1.4" },
  ".cm-lp-h3": { fontSize: "1.12em", fontWeight: "650" },
  ".cm-lp-h4, .cm-lp-h5, .cm-lp-h6": { fontWeight: "650" },
  ".cm-lp-mark": { color: "var(--faint)", fontWeight: "400" },
  ".cm-lp-strong": { fontWeight: "700" },
  ".cm-lp-em": { fontStyle: "italic" },
  ".cm-lp-strike": { textDecoration: "line-through" },
  ".cm-lp-code": { fontFamily: "var(--mono)", fontSize: "0.92em", backgroundColor: "var(--code)", borderRadius: "4px", padding: "1px 4px" },
  ".cm-lp-link": { color: "var(--accent)", textDecoration: "underline", textDecorationColor: "var(--accent-faint)", textUnderlineOffset: "3px" },
  ".cm-lp-missing": { color: "var(--muted)", textDecorationStyle: "dashed" },
  "&.cm-ctrl .cm-lp-link, &.cm-reading .cm-lp-link": { cursor: "pointer" },
  ".cm-lp-bullet": { display: "inline-block", width: "1ch", textAlign: "center", color: "var(--muted)" },
  ".cm-lp-task": { margin: "0 0.5em 0 0", width: "15px", height: "15px", verticalAlign: "-2px", cursor: "pointer", accentColor: "var(--accent)" },
  ".cm-lp-done": { textDecoration: "line-through", color: "var(--muted)" },
  ".cm-lp-quote": { borderLeft: "3px solid var(--border-strong)", color: "var(--muted)" },
  ".cm-lp-rule": { display: "inline-block", width: "100%", height: "1px", verticalAlign: "middle", backgroundColor: "var(--border-strong)" },
  ".cm-lp-codeblock": { fontFamily: "var(--mono)", fontSize: "0.92em", backgroundColor: "var(--code)" },
  ".cm-lp-table": { fontFamily: "var(--mono)", fontSize: "0.92em" },
  ".cm-lp-picture": { display: "block", maxWidth: "100%", margin: "4px 0", borderRadius: "4px" },
  ".cm-lp-picture.cm-lp-broken": { display: "none" },
});
