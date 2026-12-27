// The editor's logic, run without a browser: npm test
import { test } from "node:test";
import assert from "node:assert/strict";
import { EditorSelection, EditorState } from "@codemirror/state";
import { markdown, markdownLanguage } from "@codemirror/lang-markdown";
import { buildDecorations, linkAt } from "../src/livePreview.js";
import * as format from "../src/format.js";
import { CompletionContext } from "@codemirror/autocomplete";
import { completeNoteLink, noteLinkAt, noteLinksOn, setTargets, targets } from "../src/noteLinks.js";
import { isPicturePaste, pictureAddress, pictureFolder } from "../src/pictures.js";

/** "|" marks the cursor, or both ends of a selection. */
function state(text, extensions = []) {
  const parts = text.split("|");
  const anchor = parts[0].length, head = parts.length > 2 ? anchor + parts[1].length : anchor;
  return EditorState.create({ doc: parts.join(""), selection: EditorSelection.single(anchor, head), extensions: [markdown({ base: markdownLanguage }), extensions] });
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
/** The text as drawn: hidden marks gone, checkboxes as ☐ and ☑, bullets as •, rules as ―, pictures as {address}. */
function drawn(text, focused = true, extensions = []) {
  const s = state(text, extensions), doc = s.doc.toString();
  let out = "", at = 0;
  buildDecorations(s, [{ from: 0, to: doc.length }], focused).between(0, doc.length, (from, to, d) => {
    if (d.spec.class || from < at) return;
    const w = d.spec.widget;
    out += doc.slice(at, from) + (!w ? "" : "src" in w ? `{${w.src}}` : "checked" in w ? (w.checked ? "☑" : "☐") : w.text || "―");
    at = to;
  });
  return out + doc.slice(at);
}

test("marks show for the whole line the cursor is on, and only there", () => {
  assert.equal(drawn("a| **bold** and [link](https://x.y)\n**b** and *i*"), "a **bold** and [link](https://x.y)\nb and i");
  assert.equal(drawn("## Hea|ding\n## Other"), "## Heading\nOther");
});

test("marks show on every line a selection touches", () => {
  assert.equal(drawn("# One\n*t|wo*\n**thr|ee**\n`four`"), "One\n*two*\n**three**\nfour");
});

test("lists keep their bullets and checkboxes while their text is edited", () => {
  assert.equal(drawn("- fir|st\n- [ ] task\n- [x] done"), "• first\n☐ task\n☑ done");
  assert.equal(drawn("- [ ] ta|sk"), "☐ task");
  assert.equal(drawn("- [ ]| task"), "- [ ] task");
});

test("quotes and rules are drawn, and shown raw on the selected line", () => {
  assert.equal(drawn("> quo|te\n> more\n\n---\n"), "> quote\nmore\n\n―\n");
  assert.equal(drawn("> quote\n\n--|-\n"), "quote\n\n---\n");
});

test("no marks show without focus", () => assert.equal(drawn("|# One **two**", false), "One two"));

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

const linkable = [
  { name: "Grit Gate", text: "Grit Gate", kind: "note", headings: ["History", "People"] },
  { name: "Map [old]", text: "Map old", kind: "card" },
  { name: "Grit Gate", text: "goals/Grit Gate", kind: "goal" },
];
function linked(text) {
  const at = text.indexOf("|"), doc = at < 0 ? text : text.slice(0, at) + text.slice(at + 1);
  const s = EditorState.create({ doc, selection: { anchor: Math.max(0, at) }, extensions: [markdown({ base: markdownLanguage }), targets] });
  return s.update({ effects: setTargets.of(linkable) }).state;
}
/** The link's text as drawn, with "?" after one that leads nowhere. */
function drawnLinks(s) {
  const doc = s.doc.toString(), hidden = [], out = [];
  buildDecorations(s, [{ from: 0, to: doc.length }], false).between(0, doc.length, (from, to, d) => {
    if (d.spec.class?.includes("cm-lp-link")) out.push(doc.slice(from, to) + (d.spec.class.includes("missing") ? "?" : ""));
    else if (!d.spec.class) hidden.push(doc.slice(from, to));
  });
  return [out, hidden];
}

test("links to notes show their name, or the text given for them", () => {
  assert.deepEqual(drawnLinks(linked("See [[Grit Gate]], [[grit gate#History]] and [[Map old]]")), [["Grit Gate", "grit gate#History", "Map old"], ["[[", "]]", "[[", "]]", "[[", "]]"]]);
  const s = EditorState.create({ doc: "[[Grit Gate\u007cthe gate]] [[Nowhere]]", extensions: [markdown({ base: markdownLanguage }), targets] }).update({ effects: setTargets.of(linkable) }).state;
  assert.deepEqual(drawnLinks(s), [["the gate", "Nowhere?"], ["[[Grit Gate|", "]]", "[[", "]]"]]);
  assert.equal(noteLinkAt(s, 14), "Grit Gate");
});

test("where note links are off, brackets are only text and offer nothing", () => {
  const s = EditorState.create({ doc: "See [[Grit Gate]] and [[gr", selection: { anchor: 26 }, extensions: [markdown({ base: markdownLanguage }), targets, noteLinksOn.of(false)] }).update({ effects: setTargets.of(linkable) }).state;
  assert.deepEqual(drawnLinks(s), [[], []]);
  assert.equal(noteLinkAt(s, 8), null);
  assert.equal(completeNoteLink(new CompletionContext(s, 26, false)), null);
});

test("links in code are code", () => {
  assert.deepEqual(drawnLinks(linked("`[[Grit Gate]]`"))[0], []);
  assert.deepEqual(drawnLinks(linked("```\n[[Grit Gate]]\n```"))[0], []);
});

test("two brackets offer what can be linked to, and a # offers headings", () => {
  const offered = (text) => { const s = linked(text); return completeNoteLink(new CompletionContext(s, s.selection.main.head, false))?.options.map((o) => `${o.label} (${o.detail})`) ?? null; };
  assert.deepEqual(offered("a [[gr|"), ["Grit Gate (Note)", "Map [old] (Reference)", "Grit Gate (Goal)"]);
  assert.deepEqual(offered("a [[Grit Gate#|"), ["History (Heading)", "People (Heading)"]);
  assert.equal(offered("a [gr|"), null);
  assert.equal(offered("`[[gr|`"), null);
});

test("a link is known by its kind, and by the title a note was given", () => {
  const s = EditorState.create({ doc: "[[Boss: Phase 2]] [[reference/Map old]] [[Boss: Phase 3]]", extensions: [markdown({ base: markdownLanguage }), targets] })
    .update({ effects: setTargets.of([...linkable, { name: "Boss_ Phase 2", text: "Boss_ Phase 2", kind: "note" }]) }).state;
  assert.deepEqual(drawnLinks(s)[0], ["Boss: Phase 2", "reference/Map old", "Boss: Phase 3?"]);
});

test("picking a name inside a link takes the place of the old one", () => {
  const pick = (text) => {
    const s = linked(text), at = s.selection.main.head;
    const { from, options } = completeNoteLink(new CompletionContext(s, at, false));
    let after;
    options[0].apply({ state: s, dispatch: (change) => { after = s.update(change).state; } }, options[0], from, at);
    const doc = after.doc.toString(), { head } = after.selection.main;
    return doc.slice(0, head) + "|" + doc.slice(head);
  };
  assert.equal(pick("a [[Gr|"), "a [[Grit Gate]]|");
  assert.equal(pick("[[Gr| Old]] b"), "[[Grit Gate]]| b");
  assert.equal(pick("[[Gr| Old#History]]"), "[[Grit Gate|#History]]");
  assert.equal(pick("[[Gr| b [[Map old]]"), "[[Grit Gate]]| b [[Map old]]");
});

test("a picture is drawn in place of its link, after it on the cursor's line, and from the text's folder", () => {
  const folder = pictureFolder.of("file:///F:/Sidecar/games/x/notes/");
  assert.equal(drawn("Map:\n![](pictures/2026-12-26-1.png)|", true, folder), "Map:\n![](pictures/2026-12-26-1.png){file:///F:/Sidecar/games/x/notes/pictures/2026-12-26-1.png}");
  assert.equal(drawn("Map:|\n![](pictures/a%20b.png)", true, folder), "Map:\n{file:///F:/Sidecar/games/x/notes/pictures/a%20b.png}");
  assert.equal(drawn("![](https://x.y/a.png)", false), "{https://x.y/a.png}");
  // Without a folder, a relative link has nothing to start from, and stays text.
  assert.equal(drawn("![](pictures/a.png)", false), "![](pictures/a.png)");
  assert.equal(pictureAddress(state("", folder), "<pictures/a b.png>"), "file:///F:/Sidecar/games/x/notes/pictures/a%20b.png");
  assert.equal(pictureAddress(state("", folder), "javascript:alert(1)"), null);
});

test("only a paste with a picture and no text is a picture paste", () => {
  const picture = { kind: "file", type: "image/png" };
  assert.equal(isPicturePaste(["Files"], [picture]), true);
  assert.equal(isPicturePaste(["text/plain", "text/html", "Files"], [{ kind: "string", type: "text/plain" }, picture]), false);
  assert.equal(isPicturePaste(["Files"], [{ kind: "file", type: "application/pdf" }]), false);
  assert.equal(isPicturePaste(["text/plain"], [{ kind: "string", type: "text/plain" }]), false);
});
