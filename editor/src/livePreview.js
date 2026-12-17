// Obsidian-style live preview: Markdown marks are hidden and their text styled, except on the
// lines the cursor is on, where the raw Markdown shows. The document text is never changed,
// apart from a checkbox click, which toggles "[ ]" and "[x]".
import { syntaxTree } from "@codemirror/language";
import { Decoration, EditorView, ViewPlugin, WidgetType } from "@codemirror/view";

const hide = Decoration.replace({});
const mark = (cls) => Decoration.mark({ class: cls });
const headingLine = [1, 2, 3, 4, 5, 6].map((n) => Decoration.line({ class: `cm-lp-h${n}` }));

class BulletWidget extends WidgetType {
  eq() { return true; }
  toDOM() {
    const span = document.createElement("span");
    span.className = "cm-lp-bullet";
    span.textContent = "•";
    return span;
  }
}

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
      // The task marker is "[ ]" or "[x]"; only the middle character changes.
      view.dispatch({ changes: { from: this.pos + 1, to: this.pos + 2, insert: this.checked ? " " : "x" } });
    });
    return box;
  }
  ignoreEvent() { return false; }
}

function activeLines(state) {
  const lines = new Set();
  for (const range of state.selection.ranges) {
    const first = state.doc.lineAt(range.from).number;
    const last = state.doc.lineAt(range.to).number;
    for (let n = first; n <= last; n++) lines.add(n);
  }
  return lines;
}

function build(view) {
  const { state } = view;
  const active = activeLines(state);
  const onActiveLine = (from, to) => {
    const first = state.doc.lineAt(from).number;
    const last = state.doc.lineAt(to).number;
    for (let n = first; n <= last; n++) if (active.has(n)) return true;
    return false;
  };
  const decos = [];
  const hideRange = (from, to) => { if (to > from && state.doc.lineAt(from).number === state.doc.lineAt(to).number) decos.push(hide.range(from, to)); };

  for (const { from, to } of view.visibleRanges) {
    syntaxTree(state).iterate({
      from, to,
      enter: (node) => {
        const name = node.name;
        const heading = /^ATXHeading(\d)$/.exec(name);
        if (heading) {
          decos.push(headingLine[Number(heading[1]) - 1].range(state.doc.lineAt(node.from).from));
          return;
        }
        if (name === "HeaderMark" && node.node.parent?.name.startsWith("ATXHeading")) {
          if (!onActiveLine(node.from, node.to)) {
            // Hide "## " including the space after it.
            const after = state.doc.sliceString(node.to, node.to + 1) === " " ? node.to + 1 : node.to;
            hideRange(node.from, after);
          }
          return;
        }
        const styled = { Emphasis: "cm-lp-em", StrongEmphasis: "cm-lp-strong", InlineCode: "cm-lp-code", Strikethrough: "cm-lp-strike" }[name];
        if (styled) {
          decos.push(mark(styled).range(node.from, node.to));
          if (!onActiveLine(node.from, node.to)) {
            const markName = { Emphasis: "EmphasisMark", StrongEmphasis: "EmphasisMark", InlineCode: "CodeMark", Strikethrough: "StrikethroughMark" }[name];
            for (let child = node.node.firstChild; child; child = child.nextSibling)
              if (child.name === markName) hideRange(child.from, child.to);
          }
          return;
        }
        if (name === "Link") {
          const marks = [];
          let url = null;
          for (let child = node.node.firstChild; child; child = child.nextSibling) {
            if (child.name === "LinkMark") marks.push(child);
            if (child.name === "URL") url = child;
          }
          // [text](url): style the text; away from the cursor, hide the brackets and the url.
          if (marks.length >= 2) decos.push(mark("cm-lp-link").range(marks[0].to, marks[1].from));
          if (!onActiveLine(node.from, node.to) && marks.length >= 2) {
            hideRange(marks[0].from, marks[0].to);
            hideRange(marks[1].from, node.to);
          }
          return false;
        }
        if (name === "ListMark") {
          const text = state.doc.sliceString(node.from, node.to);
          const isTask = node.node.parent?.getChild("Task");
          if ("-*+".includes(text) && !isTask && !onActiveLine(node.from, node.to))
            decos.push(Decoration.replace({ widget: new BulletWidget() }).range(node.from, node.to));
          if (isTask && !onActiveLine(node.from, node.to)) {
            const after = state.doc.sliceString(node.to, node.to + 1) === " " ? node.to + 1 : node.to;
            hideRange(node.from, after);
          }
          return;
        }
        if (name === "TaskMarker") {
          const checked = /x/i.test(state.doc.sliceString(node.from, node.to));
          decos.push(Decoration.replace({ widget: new CheckboxWidget(checked, node.from) }).range(node.from, node.to));
          if (checked) decos.push(mark("cm-lp-done").range(node.to, state.doc.lineAt(node.to).to));
          return;
        }
      },
    });
  }
  return Decoration.set(decos, true);
}

export const livePreview = ViewPlugin.fromClass(
  class {
    constructor(view) { this.decorations = build(view); }
    update(update) {
      if (update.docChanged || update.viewportChanged || update.selectionSet) this.decorations = build(update.view);
    }
  },
  { decorations: (v) => v.decorations },
);

export const livePreviewTheme = EditorView.baseTheme({
  ".cm-lp-h1": { fontSize: "1.6em", fontWeight: "700" },
  ".cm-lp-h2": { fontSize: "1.4em", fontWeight: "700" },
  ".cm-lp-h3": { fontSize: "1.2em", fontWeight: "700" },
  ".cm-lp-h4, .cm-lp-h5, .cm-lp-h6": { fontWeight: "700" },
  ".cm-lp-strong": { fontWeight: "700" },
  ".cm-lp-em": { fontStyle: "italic" },
  ".cm-lp-strike": { textDecoration: "line-through" },
  ".cm-lp-code": { fontFamily: "Consolas, monospace", backgroundColor: "rgba(127,127,127,0.18)", borderRadius: "3px" },
  ".cm-lp-link": { color: "#4a9eff", textDecoration: "underline" },
  ".cm-lp-bullet": { display: "inline-block", width: "1ch", textAlign: "center" },
  ".cm-lp-task": { margin: "0 0.4em 0 0", verticalAlign: "middle", cursor: "pointer" },
  ".cm-lp-done": { textDecoration: "line-through", opacity: "0.6" },
});
