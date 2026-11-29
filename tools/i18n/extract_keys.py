# 訳すべき文言（日本語の鍵）を、C#（L.T / L.F の文字列）と XAML（表示の属性・要素の文字）から集める。
# 出力: keys.json = [{"ja": 文言, "where": [ファイル名, ...]}, ...]（初めて出てきた順）
import io, re, sys, json, pathlib
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(sys.argv[1])
OUT = sys.argv[2]
JA = re.compile(r'[぀-ヿ一-鿿＀-￯]')
keys = {}

def add(text, where):
    if not JA.search(text): return
    keys.setdefault(text, []).append(where) if where not in keys.get(text, []) else None

def unescape_cs(body):
    out, i = [], 0
    while i < len(body):
        c = body[i]
        if c == '\\' and i + 1 < len(body):
            n = body[i + 1]
            if n == 'n': out.append('\n'); i += 2; continue
            if n == 'r': out.append('\r'); i += 2; continue
            if n == 't': out.append('\t'); i += 2; continue
            if n == '"': out.append('"'); i += 2; continue
            if n == '\\': out.append('\\'); i += 2; continue
            if n == '0': out.append('\0'); i += 2; continue
            if n == 'u': out.append(chr(int(body[i + 2:i + 6], 16))); i += 6; continue
        out.append(c); i += 1
    return ''.join(out)

call = re.compile(r'L\.(T|F)\((@?)"((?:[^"\\]|\\.|"")*)"')
for p in sorted(ROOT.rglob('*.cs')):
    rel = p.relative_to(ROOT).as_posix()
    if 'obj/' in rel or 'bin/' in rel or rel.startswith('Localization/'): continue
    text = io.open(p, encoding='utf-8').read()
    for m in call.finditer(text):
        body = m.group(3)
        value = body.replace('""', '"') if m.group(2) else unescape_cs(body)
        add(value, p.name)

ATTRS = ('Text', 'Content', 'Header', 'Title', 'ToolTip')
for p in sorted(ROOT.rglob('*.xaml')):
    rel = p.relative_to(ROOT).as_posix()
    if 'obj/' in rel or 'bin/' in rel: continue
    tree = ET.parse(p)
    for el in tree.iter():
        for a in ATTRS:
            v = el.attrib.get(a)
            if v and not v.startswith('{'): add(v, p.name)
        if el.text and el.text.strip(): add(el.text.strip(), p.name)

items = [{"ja": k, "where": v} for k, v in keys.items()]
json.dump(items, io.open(OUT, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print(len(items), "keys")
