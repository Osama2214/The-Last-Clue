// Translations come from the server's resx files: the layout embeds them in #site-text.
// The key is the English text, so English needs no table.

let table: Record<string, string> | undefined;

function siteText(): Record<string, string> {
  if (!table) {
    try {
      table = JSON.parse(document.getElementById("site-text")?.textContent || "{}");
    } catch {
      table = {};
    }
  }
  return table!;
}

export function t(key: string, ...args: Array<string | number>): string {
  const text = Object.prototype.hasOwnProperty.call(siteText(), key) ? siteText()[key] : key;
  return text.replace(/\{(\d+)\}/g, (match, index) => (args[Number(index)] ?? match).toString());
}

export const isRtl = () => document.documentElement.dir === "rtl";
