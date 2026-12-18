// The editor's logic, run without a browser: npm test
import { test } from "node:test";
import assert from "node:assert/strict";
import { EditorSelection, EditorState } from "@codemirror/state";
import { markdown, markdownLanguage } from "@codemirror/lang-markdown";
import { buildDecorations, linkAt } from "../src/livePreview.js";
import * as format from "../src/format.js";

/** "|" marks the cursor, or both ends of a selection. */
function state(text) {
  const parts = text.split("|");
  const anchor = parts[0].length, head = parts.length > 2 ? anchor + parts[1].length : anchor;
  return EditorState.create({ doc: parts.join(""), selection: EditorSelection.single(anchor, head), extensions: [markdown({ base: markdownLanguage })] });
}
function show(s) {
  const { from, to } = s.selection.main, t = s.doc.toString();
  return from === to ? `${t.slice(0, from)}|${t.slice(from)}` : `${t.slice(0, from)}|${t.slice(from, to)}|${t.slice(to)}`;
}
function run(text, ...commands) {
  let s = state(text);
  for (const c of commands) c({ state: s, dispatch: (tr) => { s = tr.state; } });
  return show(s);
}
/** The text as drawn: hidden marks gone, checkboxes as ☐ and ☑, bullets as •, rules as ―. */
function drawn(text, focused = true) {
  const s = state(text), doc = s.doc.toString();
  let out = "", at = 0;
  buildDecorations(s, [{ from: 0, to: doc.length }], focused).between(0, doc.length, (from, to, d) => {
    if (d.spec.class || from < at) return;
    const w = d.spec.widget;
    out += doc.slice(at, from) + (!w ? "" : "checked" in w ? (w.checked ? "☑" : "☐") : w.text || "―");
    at = to;
  });
  return out + doc.slice(at);
}

test("only the element the cursor is in shows its marks", () => {
  assert.equal(drawn("a **bo|ld** and *it* and `co`"), "a **bold** and it and co");
  assert.equal(drawn("a| **bold** and [link](https://x.y)"), "a bold and link");
  assert.equal(drawn("[li|nk](https://x.y) **b**"), "[link](https://x.y) b");
});

test("heading marks show only with the cursor at the start", () => {
  assert.equal(drawn("## Hea|ding"), "Heading");
  assert.equal(drawn("## |Heading"), "## Heading");
});

test("lists keep their bullets and checkboxes while their text is edited", () => {
  assert.equal(drawn("- fir|st\n- [ ] task\n- [x] done"), "• first\n☐ task\n☑ done");
  assert.equal(drawn("- [ ] ta|sk"), "☐ task");
  assert.equal(drawn("- [ ]| task"), "- [ ] task");
});

test("quotes and rules are drawn, and shown raw at the cursor", () => {
  assert.equal(drawn("> quo|te\n\n---\n"), "quote\n\n―\n");
  assert.equal(drawn("> quote\n\n--|-\n"), "quote\n\n---\n");
});

test("no marks show without focus, or while selecting", () => {
  assert.equal(drawn("|# One **two**", false), "One two");
  assert.equal(drawn("# One |**two**|"), "One two");
});

test("empty links and checkboxes don't break the preview", () => {
  for (const text of ["|\n\n[](https://x.y)", "- [x] |", "- [x]|", "|[]()", "****|", "```|", "> |"]) assert.doesNotThrow(() => drawn(text), text);
});

test("bold applies to the word or selection, and turns off again", () => {
  assert.equal(run("one tw|o", format.toggleBold), "one **tw|o**");
  assert.equal(run("one tw|o", format.toggleBold, format.toggleBold), "one tw|o");
  assert.equal(run("one |two |three", format.toggleBold), "one **|two|** three");
  assert.equal(run("one |two| three", format.toggleBold, format.toggleBold), "one |two| three");
});

test("bold with no word makes a pair to type in, and steps out at the end", () => {
  assert.equal(run("a |", format.toggleBold), "a **|**");
  assert.equal(run("a |", format.toggleBold, format.toggleBold), "a |");
  assert.equal(run("|", format.toggleBold, format.toggleBold), "|");
  assert.equal(run("a **bold|** b", format.toggleBold), "a **bold**| b");
});

test("bold over several lines wraps each line's text, not its marks", () => {
  assert.equal(run("|- one\n\n- [ ] two|", format.toggleBold), "- **|one**\n\n- [ ] **two|**");
});

test("italic nests in bold", () => assert.equal(run("**wo|rd**", format.toggleItalic), "***wo|rd***"));

test("link command selects what to type next", () => {
  assert.equal(run("see |wiki| now", format.insertLink), "see [wiki](|https://|) now");
  assert.equal(run("|https://x.y|", format.insertLink), "[|](https://x.y)");
  assert.equal(run("[wi|ki](https://x.y)", format.insertLink), "[wiki](|https://x.y|)");
});

test("line commands toggle and convert", () => {
  assert.equal(run("tex|t", format.cycleHeading), "# tex|t");
  assert.equal(run("### tex|t", format.cycleHeading), "tex|t");
  assert.equal(run("|", format.toggleBullets), "- |");
  assert.equal(run("- a|", format.toggleTasks), "- [ ] a|");
  assert.equal(run("- [x] a|", format.toggleTasks), "a|");
  assert.equal(run("|a\n\nb|", format.toggleBullets).replaceAll("|", ""), "- a\n\n- b");
  assert.equal(run("a|", format.toggleQuote, format.toggleQuote), "a|");
});

test("Enter continues a list, and ends it on an empty item", () => {
  assert.equal(run("- a|", format.continueList), "- a\n- |");
  assert.equal(run("- [x] a|", format.continueList), "- [x] a\n- [ ] |");
  assert.equal(run("- a\n- |", format.continueList), "- a\n|");
});

test("only web addresses open", () => {
  const at = (t) => linkAt(state(t), t.indexOf("|"));
  assert.equal(at("[wi|ki](https://x.y/z)"), "https://x.y/z");
  assert.equal(at("go https://x|.y/z"), "https://x.y/z");
  assert.equal(at("[b|ad](file:///c:/windows/notepad.exe)"), null);
  assert.equal(at("pla|in"), null);
});

test("inline formatting over several lines undoes itself", () => {
  for (const command of [format.toggleBold, format.toggleItalic, format.toggleStrike, format.toggleCode])
    for (const text of ["|- one\n- two|", "|one\n\ntwo|\n\nmore"]) assert.equal(run(text, command, command).replaceAll("|", ""), text.replaceAll("|", ""));
});

test("inline formatting extends over text that already has it", () => {
  assert.equal(run("|a **b** c|", format.toggleBold), "**|a b c|**");
  assert.equal(run("|- **one**\n- two|", format.toggleBold).replaceAll("|", ""), "- **one**\n- **two**");
});

test("inline formatting leaves code, rules, tables and addresses alone", () => {
  const text = "a\n\n```\ncode\n```\n\n---\n\n| A | B |\n|---|---|\n| 1 | 2 |\n";
  // Not state(): the table has "|" of its own.
  const all = EditorState.create({ doc: text, selection: { anchor: 0, head: text.length }, extensions: [markdown({ base: markdownLanguage })] });
  let after; format.toggleBold({ state: all, dispatch: (tr) => { after = tr.state.doc.toString(); } });
  assert.equal(after, text.replace("a", "**a**"));
  assert.equal(run("https://exam|ple.com/a", format.toggleBold), "https://exam|ple.com/a");
});

test("link command handles addresses, images and code", () => {
  assert.equal(run("https://exam|ple.com/a", format.insertLink), "[|](https://example.com/a)");
  assert.equal(run("<https://exam|ple.com>", format.insertLink), "[|](https://example.com)");
  assert.equal(run("![al|t](x.png)", format.insertLink), "![alt](|x.png|)");
  assert.equal(run("`co|de`", format.insertLink), "`co|de`");
});

test("line commands change only selected lines, after any quote or list marks", () => {
  assert.equal(run("|a\n|b", format.toggleBullets).replaceAll("|", ""), "- a\nb");
  assert.equal(run("- item|", format.cycleHeading), "- # item|");
  assert.equal(run("> item|", format.cycleHeading), "> # item|");
  assert.equal(run("- [ ] item|", format.cycleHeading), "- [ ] item|");
  assert.equal(run("1. [ ] a|", format.toggleTasks), "- [ ] a|");
  assert.equal(run("> - a|", format.toggleTasks), "> - [ ] a|");
  assert.equal(run("```\nco|de\n```", format.toggleBullets), "```\nco|de\n```");
});
