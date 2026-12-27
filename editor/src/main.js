// Sidecar's notes editor, also used for a reference card's text. C# loads a text with window.sidecar.load(text, options) and receives
// {type: "ready"}, {type: "changed", id, text}, {type: "open", url}, {type: "link", text, line} and {type: "pastePicture", id} messages
// through the web view's bridge. A pasted picture comes back typed as a link with window.sidecar.insert(text, id).
import { EditorState } from "@codemirror/state";
import { EditorView, keymap, drawSelection, highlightActiveLine, placeholder } from "@codemirror/view";
import { defaultKeymap, history, historyKeymap, indentWithTab } from "@codemirror/commands";
import { deleteMarkupBackward, markdown, markdownLanguage } from "@codemirror/lang-markdown";
import { autocompletion } from "@codemirror/autocomplete";
import { completeNoteLink, insertNoteLink, noteLinkAt, noteLinksOn, setTargets, targets } from "./noteLinks.js";
import { linkAt, livePreview, livePreviewTheme } from "./livePreview.js";
import { isPicturePaste, pictureFolder } from "./pictures.js";
import { continueList, cycleHeading, enclosing, insertLink, toggleBold, toggleBullets, toggleCode, toggleItalic, toggleQuote, toggleStrike, toggleTasks } from "./format.js";

function send(message) {
  const body = JSON.stringify(message);
  if (typeof window.invokeCSharpAction === "function") window.invokeCSharpAction(body);
  else if (window.chrome?.webview) window.chrome.webview.postMessage(body);
}

const bar = document.getElementById("bar");
const commands = {
  bold: toggleBold, italic: toggleItalic, strike: toggleStrike, code: toggleCode, link: insertLink, note: insertNoteLink,
  heading: cycleHeading, bullets: toggleBullets, tasks: toggleTasks, quote: toggleQuote,
};
const activeWhen = { bold: "StrongEmphasis", italic: "Emphasis", strike: "Strikethrough", code: "InlineCode", link: "Link" };

let linkTargets = []; // kept here too, since loading a note starts with a new state
let loadId = 0; // which load the text came from, so C# can drop a message that arrives after the next one

const view = new EditorView({
  parent: document.getElementById("editor"),
  state: EditorState.create({ doc: "" }),
});

function updateBar(state, focused) {
  const { from, to } = state.selection.main;
  for (const [name, node] of Object.entries(activeWhen))
    bar.querySelector(`[data-command=${name}]`).classList.toggle("on", focused && enclosing(state, node, from, to) !== null);
}

function createState(text, readOnly, noteLinks, folder) {
  return EditorState.create({
    doc: text,
    extensions: [
      history(),
      drawSelection(),
      highlightActiveLine(),
      EditorView.lineWrapping,
      EditorState.readOnly.of(readOnly),
      EditorView.editable.of(!readOnly),
      readOnly ? [] : placeholder("Start typing. Markdown works too."),
      markdown({ base: markdownLanguage, addKeymap: false }),
      noteLinksOn.of(noteLinks),
      pictureFolder.of(folder),
      targets,
      livePreview,
      livePreviewTheme,
      autocompletion({ override: [completeNoteLink], icons: false }),
      // EditorView.theme outranks CodeMirror's defaults (monospace, black cursor, pale selection),
      // which page CSS can't. The colors are variables in index.html, one set per color scheme.
      EditorView.theme({
        ".cm-scroller": { fontFamily: "var(--sans)", lineHeight: "1.6", padding: "10px 0" },
        ".cm-line": { padding: "0 16px" },
        ".cm-line.cm-lp-quote": { paddingLeft: "13px" },
        ".cm-cursor, .cm-dropCursor": { borderLeft: "2px solid var(--accent)" },
        // The line highlight means "typing goes here", so it only shows when that's true.
        ".cm-activeLine": { backgroundColor: "transparent" },
        "&.cm-focused .cm-activeLine": { backgroundColor: "var(--active-line)" },
        ".cm-line.cm-lp-codeblock, &.cm-focused .cm-line.cm-lp-codeblock": { backgroundColor: "var(--code)" },
        ".cm-selectionBackground, &.cm-focused > .cm-scroller > .cm-selectionLayer .cm-selectionBackground": { background: "var(--selection)" },
        ".cm-placeholder": { color: "var(--faint)" },
        ".cm-tooltip": { backgroundColor: "var(--raised)", border: "1px solid var(--border-strong)", borderRadius: "7px", overflow: "hidden" },
        ".cm-tooltip.cm-tooltip-autocomplete > ul": { fontFamily: "var(--sans)", fontSize: "13px", maxWidth: "min(380px, 95vw)", minWidth: "220px" },
        ".cm-tooltip.cm-tooltip-autocomplete > ul > li": { display: "flex", gap: "12px", justifyContent: "space-between", padding: "5px 10px", lineHeight: "1.4" },
        ".cm-tooltip-autocomplete .cm-completionLabel": { overflow: "hidden", textOverflow: "ellipsis" },
        ".cm-tooltip.cm-tooltip-autocomplete > ul > li[aria-selected]": { backgroundColor: "var(--selection)", color: "var(--text)" },
        ".cm-completionMatchedText": { textDecoration: "none", fontWeight: "650" },
        ".cm-completionDetail": { color: "var(--muted)", fontStyle: "normal", marginLeft: "0" },
      }),
      EditorView.domEventHandlers({
        // Ctrl+click opens a link; with nothing to type, a click does.
        mousedown(event, view) {
          if (event.button !== 0 || !(event.ctrlKey || view.state.readOnly) || !event.target.closest?.(".cm-lp-link")) return false;
          const pos = view.posAtCoords({ x: event.clientX, y: event.clientY });
          const text = pos === null ? null : noteLinkAt(view.state, pos);
          if (text) {
            send({ type: "link", text, line: view.state.doc.lineAt(pos).number - 1 });
            return true;
          }
          const url = pos === null ? null : linkAt(view.state, pos);
          if (!url) return false;
          send({ type: "open", url });
          return true;
        },
        // C# reads the picture from the clipboard itself, rather than have it sent here and back.
        paste(event, view) {
          const data = event.clipboardData;
          if (view.state.readOnly || !view.state.facet(pictureFolder) || !data || !isPicturePaste([...data.types], [...data.items])) return false;
          event.preventDefault();
          send({ type: "pastePicture", id: loadId });
          return true;
        },
      }),
      keymap.of([
        { key: "Enter", run: continueList },
        { key: "Backspace", run: deleteMarkupBackward },
        { key: "Mod-b", run: toggleBold },
        { key: "Mod-i", run: toggleItalic },
        { key: "Mod-k", run: insertLink },
        ...defaultKeymap, ...historyKeymap, indentWithTab,
      ]),
      EditorView.updateListener.of((update) => {
        if (update.docChanged) send({ type: "changed", id: loadId, text: update.state.doc.toString() });
        if (update.docChanged || update.selectionSet || update.focusChanged) updateBar(update.state, update.view.hasFocus);
      }),
    ],
  });
}

bar.addEventListener("mousedown", (e) => e.preventDefault()); // keep the cursor and selection in the note
bar.addEventListener("click", (e) => {
  const command = commands[e.target.closest("button")?.dataset.command];
  if (!command || view.state.readOnly) return;
  command(view);
  view.focus();
});

// Show a hand over links while Ctrl is held, since that's when a click opens them.
const ctrl = (on) => view.dom.classList.toggle("cm-ctrl", on);
window.addEventListener("keydown", (e) => {
  if (e.key === "Control") ctrl(true);
  // Reloading the page would drop the undo history for nothing.
  if (e.key === "F5" || (e.ctrlKey && e.key.toLowerCase() === "r")) e.preventDefault();
});
window.addEventListener("keyup", (e) => { if (e.key === "Control") ctrl(false); });
window.addEventListener("blur", () => ctrl(false));

window.sidecar = {
  /** options: id, sent back with every change; readOnly; focus, to start typing at once; keepPlace, when the same text changed on disk; noteLinks, false where [[...]] is only text;
   * folder, the text's folder as a file:// address ending in "/", which picture links start from, or null where pictures can't be pasted. */
  load(text, { id = 0, readOnly = false, focus = false, keepPlace = false, noteLinks = true, folder = null } = {}) {
    const head = view.state.selection.main.head, scroll = view.scrollSnapshot();
    loadId = id;
    view.setState(createState(text, readOnly, noteLinks, folder));
    view.dispatch({ effects: setTargets.of(linkTargets) });
    view.dom.classList.toggle("cm-reading", readOnly);
    bar.hidden = readOnly;
    bar.querySelector("[data-command=note]").hidden = !noteLinks;
    updateBar(view.state, false);
    if (keepPlace) view.dispatch({ selection: { anchor: Math.min(head, view.state.doc.length) }, effects: scroll });
    else view.scrollDOM.scrollTop = 0;
    if (focus && !readOnly) view.focus();
  },
  /** What "[[" can link to: [{name, text, kind: "note" | "card" | "goal", headings}]. */
  targets(list) {
    linkTargets = list;
    if (view.state.field(targets, false)) view.dispatch({ effects: setTargets.of(list) });
  },
  /** Types a pasted picture's link where the cursor is, unless another text was loaded since. */
  insert(text, id) {
    if (id !== loadId || view.state.readOnly) return;
    view.dispatch(view.state.replaceSelection(text), { scrollIntoView: true, userEvent: "input.paste" });
    view.focus();
  },
  /** Brings a line into view with the cursor on it, counted from 0. */
  goToLine(line) {
    const { from } = view.state.doc.line(Math.max(1, Math.min(line + 1, view.state.doc.lines)));
    view.dispatch({ selection: { anchor: from }, effects: EditorView.scrollIntoView(from, { y: "center" }) });
  },
};

send({ type: "ready" });
