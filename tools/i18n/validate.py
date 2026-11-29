# 訳ファイルの検証: python -X utf8 validate.py keys.json <訳ファイル.json>
# 確かめること: 全件そろっている／余分な鍵が無い／{0} などの差し込みが同じ／先頭・末尾の改行が同じ／改行の数が同じ／
# 訳が空でない／（日本語以外の言語なら）かな・カタカナが残っていない
import io, re, sys, json

keys = [k["ja"] for k in json.load(io.open(sys.argv[1], encoding='utf-8'))]
path = sys.argv[2]
code = path.replace('\\', '/').rsplit('/', 1)[-1].rsplit('.', 1)[0]
tr = json.load(io.open(path, encoding='utf-8'))
PH = re.compile(r'\{\d+(?:[,:][^}]*)?\}')
KANA = re.compile(r'[぀-ヿ]')
problems = []
for k in keys:
    if k not in tr:
        problems.append(f"MISSING: {k!r}")
        continue
    v = tr[k]
    if not isinstance(v, str) or not v.strip():
        problems.append(f"EMPTY: {k!r}")
        continue
    if sorted(PH.findall(k)) != sorted(PH.findall(v)):
        problems.append(f"PLACEHOLDER: {k!r} -> {v!r}")
    if k.count('\n') != v.count('\n'):
        problems.append(f"NEWLINES ({k.count(chr(10))} vs {v.count(chr(10))}): {k!r} -> {v!r}")
    if (k.startswith('\n') != v.startswith('\n')) or (k.endswith('\n') != v.endswith('\n')):
        problems.append(f"EDGE NEWLINE: {k!r} -> {v!r}")
    if (k.endswith(' ') != v.endswith(' ')):
        problems.append(f"TRAILING SPACE: {k!r} -> {v!r}")
    if code != 'ja' and KANA.search(v):
        problems.append(f"JAPANESE LEFT: {k!r} -> {v!r}")
    # 書式の波かっこの対応（{{ }} 以外の単独の { } は壊れる）
    stripped = PH.sub('', v).replace('{{', '').replace('}}', '')
    if '{' in stripped or '}' in stripped:
        problems.append(f"BRACE: {k!r} -> {v!r}")
extra = [k for k in tr if k not in set(keys)]
for k in extra:
    problems.append(f"EXTRA KEY: {k!r}")
print(f"{code}: {len(keys)} keys, {len(problems)} problems")
for p in problems[:80]:
    print("  " + p)
sys.exit(1 if problems else 0)
