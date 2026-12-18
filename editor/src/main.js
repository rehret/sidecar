// Sidecar's notes editor. C# loads a note with window.sidecar.load(text) and receives
// {type: "ready"} and {type: "changed", text} messages through the web view's bridge.
import { EditorState } from "@codemirror/state";
import { EditorView, keymap, drawSelection, highlightActiveLine } from "@codemirror/view";
import { defaultKeymap, history, historyKeymap, indentWithTab } from "@codemirror/commands";
import { markdown, markdownLanguage } from "@codemirror/lang-markdown";
import { livePreview, livePreviewTheme } from "./livePreview.js";

function send(message) {
  const body = JSON.stringify(message);
  if (typeof window.invokeCSharpAction === "function") window.invokeCSharpAction(body);
  else if (window.chrome?.webview) window.chrome.webview.postMessage(body);
}

let loading = false;
const view = new EditorView({
  parent: document.getElementById("editor"),
  state: EditorState.create({ doc: "" }),
});

function createState(text) {
  return EditorState.create({
    doc: text,
    extensions: [
      history(),
      drawSelection(),
      highlightActiveLine(),
      EditorView.lineWrapping,
      markdown({ base: markdownLanguage }),
      livePreview,
      livePreviewTheme,
      // EditorView.theme outranks CodeMirror's defaults (monospace, black cursor, pale selection),
      // which page CSS can't. The colors are variables in index.html, one set per color scheme.
      EditorView.theme({
        ".cm-scroller": { fontFamily: '"Segoe UI", sans-serif', lineHeight: "1.55" },
        ".cm-cursor, .cm-dropCursor": { borderLeft: "2px solid var(--cursor)" },
        ".cm-activeLine": { backgroundColor: "var(--active-line)" },
        ".cm-selectionBackground, &.cm-focused > .cm-scroller > .cm-selectionLayer .cm-selectionBackground": { background: "var(--selection)" },
      }),
      keymap.of([...defaultKeymap, ...historyKeymap, indentWithTab]),
      EditorView.updateListener.of((update) => {
        if (update.docChanged && !loading) send({ type: "changed", text: update.state.doc.toString() });
      }),
    ],
  });
}

window.sidecar = {
  load(text, readOnly) {
    loading = true;
    view.setState(createState(text));
    view.contentDOM.contentEditable = readOnly ? "false" : "true";
    loading = false;
    if (!readOnly) view.focus();
  },
};

send({ type: "ready" });
