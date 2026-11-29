#!/usr/bin/env python3
"""
Builds WpfGram/Assets/Emoji/emoji.json (the emoji panel's data) from Unicode's emoji-test.txt.

    python tools/emoji/generate_emoji_json.py --version 15.1 \
        --font external/EmojiRendering/EmojiRendering/Fonts/apple.ttf

    python tools/emoji/generate_emoji_json.py --input emoji-test.txt   # a local copy, no font check

Only fully-qualified emoji are kept, in emoji-test.txt order, grouped into the panel's categories.
Skin tone variants are not listed on their own: an emoji with all five uniform variants (one tone
modifier, the same in every place of a sequence) gets them in "v", light to dark. Mixed-tone
sequences (two people with different tones) are left out, as in Telegram's panel.

With --font (needs `pip install fonttools`), emoji the font cannot draw as one glyph are dropped:
EmojiTextBlock draws with that font only, and a missing ZWJ sequence would fall apart into pieces.

Output format (compact, UTF-8, no BOM):
    {"source": "emoji-test.txt 15.1", "categories": [
        {"id": "smileys", "emoji": [{"e": "😀", "n": "grinning face"},
                                   {"e": "👋", "n": "waving hand", "v": ["👋🏻", "👋🏼", "👋🏽", "👋🏾", "👋🏿"]}]}]}
"""
import argparse
import json
import os
import re
import sys
import urllib.request

# emoji-test.txt group -> panel category id (Component: skin tones and hair styles alone, not shown).
GROUPS = {
    "Smileys & Emotion": "smileys",
    "People & Body": "people",
    "Animals & Nature": "nature",
    "Food & Drink": "food",
    "Activities": "activity",
    "Travel & Places": "travel",
    "Objects": "objects",
    "Symbols": "symbols",
    "Flags": "flags",
}
CATEGORY_ORDER = ["smileys", "people", "nature", "food", "activity", "travel", "objects", "symbols", "flags"]

TONES = [0x1F3FB, 0x1F3FC, 0x1F3FD, 0x1F3FE, 0x1F3FF]
VS16 = 0xFE0F
LINE = re.compile(r"^([0-9A-F ]+?)\s*;\s*([a-z-]+)\s*#\s*\S+\s+E(\d+\.\d+)\s+(.+)$")


def parse(text):
    """Yields (category, codepoints, emoji version, name) of every fully-qualified emoji."""
    category = None
    for raw in text.splitlines():
        line = raw.strip()
        if line.startswith("# group:"):
            category = GROUPS.get(line[len("# group:"):].strip())
            continue
        if not line or line.startswith("#") or category is None:
            continue
        m = LINE.match(line)
        if not m or m.group(2) != "fully-qualified":
            continue
        cps = tuple(int(c, 16) for c in m.group(1).split())
        yield category, cps, m.group(3), m.group(4).strip()


class FontCheck:
    """Can the font draw a code point sequence as one glyph (cmap, then GSUB ligatures)?"""

    def __init__(self, path):
        try:
            from fontTools.ttLib import TTFont
        except ImportError:
            sys.exit("--font needs fontTools: pip install fonttools")
        font = TTFont(path, lazy=True)
        self.cmap = font.getBestCmap()
        self.ligatures = {}  # first glyph -> list of component tuples
        if "GSUB" in font:
            for lookup in font["GSUB"].table.LookupList.Lookup:
                for sub in lookup.SubTable:
                    if lookup.LookupType == 7:  # extension
                        sub = sub.ExtSubTable
                    for first, ligs in getattr(sub, "ligatures", {}).items():
                        self.ligatures.setdefault(first, []).extend(tuple(l.Component) for l in ligs)

    def _drawable(self, cps):
        glyphs = []
        for cp in cps:
            g = self.cmap.get(cp)
            if g is None:
                return False
            glyphs.append(g)
        if len(glyphs) == 1:
            return True
        return tuple(glyphs[1:]) in self.ligatures.get(glyphs[0], [])

    def can_draw(self, cps):
        # Fonts differ in whether their ligatures include U+FE0F; accept either form.
        without_vs = tuple(cp for cp in cps if cp != VS16)
        return self._drawable(cps) or (without_vs != cps and self._drawable(without_vs))


def build(text, font=None):
    entries = {}   # base codepoints -> entry dict
    order = {c: [] for c in CATEGORY_ORDER}
    variants = {}  # base codepoints -> {tone index: emoji}
    dropped = 0

    for category, cps, version, name in parse(text):
        tones = {cp for cp in cps if cp in TONES}
        if font is not None and not font.can_draw(cps):
            dropped += 1
            continue
        if tones:
            if len(tones) != 1:
                continue  # mixed tones
            base = tuple(cp for cp in cps if cp not in TONES)
            variants.setdefault(base, {})[TONES.index(tones.pop())] = "".join(map(chr, cps))
            continue
        entry = {"e": "".join(map(chr, cps)), "n": name}
        entries[cps] = entry
        order[category].append(cps)

    for base, by_tone in variants.items():
        # The base of a toned sequence may be listed with U+FE0F (e.g. ☝️ vs ☝🏻).
        target = entries.get(base) or entries.get(tuple(list(base[:1]) + [VS16] + list(base[1:])))
        if target is not None and len(by_tone) == len(TONES):
            target["v"] = [by_tone[i] for i in range(len(TONES))]

    categories = [{"id": c, "emoji": [entries[cps] for cps in order[c]]} for c in CATEGORY_ORDER]
    return categories, dropped


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--input", help="a local emoji-test.txt")
    source.add_argument("--version", help="download https://unicode.org/Public/emoji/<version>/emoji-test.txt")
    parser.add_argument("--font", help="drop emoji this font cannot draw (needs fonttools)")
    parser.add_argument("--output", default=os.path.join(os.path.dirname(__file__), "..", "..",
                                                          "WpfGram", "Assets", "Emoji", "emoji.json"))
    args = parser.parse_args()

    if args.input:
        with open(args.input, encoding="utf-8") as f:
            text = f.read()
    else:
        url = f"https://unicode.org/Public/emoji/{args.version}/emoji-test.txt"
        with urllib.request.urlopen(url) as response:
            text = response.read().decode("utf-8")

    version = re.search(r"^# Version: (\S+)", text, re.MULTILINE)
    categories, dropped = build(text, FontCheck(args.font) if args.font else None)
    data = {"source": f"emoji-test.txt {version.group(1) if version else '?'}", "categories": categories}

    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    with open(args.output, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, separators=(",", ":"))
        f.write("\n")

    total = sum(len(c["emoji"]) for c in categories)
    toned = sum(1 for c in categories for e in c["emoji"] if "v" in e)
    print(f"{args.output}: {total} emoji ({toned} with skin tones), {dropped} dropped by the font check")


if __name__ == "__main__":
    main()
