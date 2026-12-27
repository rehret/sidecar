// Pictures in the text: ![](pictures/x.png) is drawn as the picture, and a picture pasted while
// typing is saved by C#, which then types the link. Links start from the text's own folder.
import { Facet } from "@codemirror/state";
import { WidgetType } from "@codemirror/view";

/** The text's folder as a file:// address ending in "/", or null where pictures can't be pasted or shown from a relative link. */
export const pictureFolder = Facet.define({ combine: (values) => values[0] ?? null });

/** Where a picture link points, or null for what isn't a picture address. */
export function pictureAddress(state, link) {
  const text = link.replace(/^<|>$/g, "");
  let address;
  try { address = new URL(text, state.facet(pictureFolder) ?? undefined); }
  catch { return null; }
  return ["file:", "http:", "https:"].includes(address.protocol) ? address.href : null;
}

/** Whether a paste holds a picture and no text. Word and web pages copy a picture of the text along with it. */
export function isPicturePaste(types, items) {
  return !types.includes("text/plain") && items.some((item) => item.kind === "file" && item.type.startsWith("image/"));
}

export class PictureWidget extends WidgetType {
  constructor(src) { super(); this.src = src; }
  eq(other) { return other.src === this.src; }
  toDOM(view) {
    const picture = document.createElement("img");
    picture.className = "cm-lp-picture";
    picture.alt = "";
    // The line grows once the picture arrives, and CodeMirror has to measure it again.
    picture.addEventListener("load", () => view.requestMeasure());
    picture.addEventListener("error", () => picture.classList.add("cm-lp-broken"));
    picture.src = this.src;
    return picture;
  }
  ignoreEvent() { return false; }
}
