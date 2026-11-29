# hi python good to see you here
"""
Generates C# for Box3D's public API straight from the headers. This is primarily because our pinned Box3D commit will move rather fast.
python3 generate.py <path to box3d checkout> [output directory]

clang does the parsing... Its AST for the types, its record layouts for the exact sizes and offsets.
Obviously, anything that goes wrong is an error.
WRITTEN FOR BOX3D_DOUBLE_PRECISION. PLEASE COMPILE BOX3D WITH THAT FLAG. OR I WILL COME AFTER YOU IN YOUR SLEEP (/j). THANKS.
"""

# pylint: disable=missing-docstring, line-too-long, multiple-imports, multiple-statements, consider-using-f-string, broad-except

import json, os, re, subprocess, sys, tempfile, argparse
from html import escape

NAMESPACE = "Stratosphere.Box3D"
CLASS = "Box3DNative"
LIBRARY = "box3d"
NOT_EXPORTED = {"b3InternalAssert", "b3World_DumpShapeBounds"} # declared in the headers but not actually exported by the library

PRIMS = {
    "void": "void", "bool": "bool", "_Bool": "bool",
    "char": "byte", "signed char": "sbyte", "unsigned char": "byte",
    "short": "short", "unsigned short": "ushort", "int": "int", "unsigned int": "uint",
    "long long": "long", "unsigned long long": "ulong", "float": "float", "double": "double",
    "int8_t": "sbyte", "uint8_t": "byte", "int16_t": "short", "uint16_t": "ushort",
    "int32_t": "int", "uint32_t": "uint", "int64_t": "long", "uint64_t": "ulong",
    "size_t": "nuint", "intptr_t": "nint", "uintptr_t": "nuint", "ptrdiff_t": "nint", # what the fuck are these types.
}

KEYWORDS = set("abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while".split())

def die(msg): sys.exit("generate.py: " + msg)
def ident(n): return "@" + n if n in KEYWORDS else n

def clang_it(args, capture_stderr=False):
    p = subprocess.run(["clang", "-fsyntax-only", "-DBOX3D_DOUBLE_PRECISION"] + pindefines() + args, capture_output=True, text=True, check=False)
    if p.returncode != 0 and not capture_stderr: die("clang failed:\n" + p.stderr[:2000])
    return p

def pindefines():
    pins = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "natives", "pins.sh")
    m = re.search(r"^BOX3D_MAX_WORLDS=(\d+)", open(pins, encoding="utf-8").read(), re.M) if os.path.exists(pins) else None
    return ["-DB3_MAX_WORLDS=" + m.group(1)] if m else []

def load(root):
    inc = os.path.join(root, "include")
    with tempfile.TemporaryDirectory() as tmp:
        src = os.path.join(tmp, "all.c")
        open(src, "w", encoding="utf-8").write('#include "box3d/box3d.h"\n')
        ast = json.loads(clang_it(["-I", inc, "-Xclang", "-ast-dump=json", src]).stdout)["inner"]
        lay = clang_it(["-I", inc, "-Xclang", "-fdump-record-layouts-complete", src], True)
        layouts = lay.stdout + lay.stderr
        macros = subprocess.run(["clang", "-E", "-dM", "-DBOX3D_DOUBLE_PRECISION", "-I", inc, src] + pindefines(), capture_output=True, text=True, check=False).stdout
    return ast, layouts, macros

class Layout:
    def __init__(self, name): self.name, self.lines, self.size, self.align = name,[],0,0

def layoutss(text: str):
    out, cur = {}, None
    for raw in text.splitlines():
        if "*** Dumping AST Record Layout" in raw:
            cur = None; continue
        m = re.match(r"\s*(\d+)(?::(\d+)-(\d+))? \| (\s*)(.*)$", raw)
        if m:
            off, b0, b1, indent, body = m.groups()
            depth = len(indent)//2
            if depth == 0:
                nm = re.match(r"(?:struct|union) (\S+)$", body)
                cur = Layout(nm.group(1) if nm else body)
                if nm and "::" not in nm.group(1): out[nm.group(1)] = cur
                continue
            if cur is not None:
                cur.lines.append((int(off), (int(b0), int(b1)) if b0 else None, depth, body.rstrip()))
            continue
        m = re.match(r"\s*\| \[sizeof=(\d+), (?:dsize=\d+, )?align=(\d+)", raw)
        if m and cur is not None: cur.size, cur.align = int(m.group(1)), int(m.group(2)); cur = None
    return out

class Types:
    def __init__(self, ast):
        self.records, self.enums, self.funcs, self.aliases = {},{},{},{}
        self.arrays = {}
        for n in ast:
            k = n['kind']
            if k == "RecordDecl" and n.get("completeDefinition") and n.get('name', '').startswith('b3'): self.records[n['name']] = n
            elif k == "EnumDecl" and n.get("name", "").startswith("b3"): self.enums[n["name"]] = n
        for n in ast:
            if n["kind"] != "TypedefDecl" or not n["name"].startswith("b3"): continue
            inner = n.get("inner", [])
            if inner and inner[0]["kind"] == "FunctionProtoType": self.funcs[n["name"]] = inner[0]
            elif n["name"] not in self.records and n["name"] not in self.enums:
                self.aliases[n["name"]] = n["type"]["qualType"]

        self.incomplete = {n["name"] for n in ast if n["kind"] == "RecordDecl" and not n.get("completeDefinition") and n.get("name", "").startswith("b3")}
        for name, q in list(self.aliases.items()):
            m = re.match(r"^struct (\w+)$", q)
            if m and m.group(1) not in self.records:
                self.incomplete.add(name); self.incomplete.add(m.group(1)); del self.aliases[name]

    def cs(self, q):
        q = q.strip()
        q = re.sub(r"\b(const|volatile|restrict)\b", "", q); q = re.sub(r"\b(struct|enum|union)\b ", "", q); q = q.strip()
        m = re.match(r"^(.*)\[(\d+)\]$", q)
        if m:
            elem = self.cs(m.group(1)); n = int(m.group(2))
            name = "InlineArray%d_%s" % (n, re.sub(r"\W+", "_", elem).strip("_"))
            self.arrays[name] = (elem, n); return name
        if q.endswith("*"):
            base = q[:-1].strip()
            if base in self.funcs: return self.fnptr(self.funcs[base])
            if base in self.incomplete or base == "void": return "void*"
            return self.cs(base) + "*"
        m = re.match(r"^(.*?)\s*\(\*\)\s*\((.*)\)$", q)
        if m:
            parts, depth, cur = [], 0, ""
            for ch in m.group(2):
                if ch == "(": depth += 1
                elif ch == ")": depth -= 1
                if ch == "," and depth == 0: parts.append(cur.strip()); cur = ""
                else: cur += ch
            if cur.strip(): parts.append(cur.strip())
            if parts == ["void"]: parts = []
            return "delegate* unmanaged[Cdecl]<" + ", ".join([self.cs(p) for p in parts] + [self.cs(m.group(1))]) + ">"
        if q in PRIMS: return PRIMS[q]
        if q in self.records or q in self.enums: return q
        if q in self.aliases: return self.cs(self.aliases[q])
        if "(" in q: die("can't read type: " + q)
        die("don't know type '%s'" % q)

    def fnptr(self, proto):
        parts = [self.cs(p["type"]["qualType"]) for p in proto["inner"]]
        return "delegate* unmanaged[Cdecl]<" + ", ".join(parts[1:] + [parts[0]]) + ">"

def para_text(p): return " ".join(t["text"].strip() for t in p.get("inner", []) if t["kind"] == "TextComment" and t["text"].strip())

def doc(node, indent):
    full = next((c for c in node.get("inner", []) if c["kind"] == "FullComment"), None)
    pad = " " * indent
    if not full: return ""
    summary, params, rets, notes = [], [], [], []
    for c in full.get("inner", []):
        if c["kind"] == "ParagraphComment":
            t = para_text(c)
            if t: summary.append(t)
        elif c["kind"] == "ParamCommandComment":
            p = next((i for i in c.get("inner", []) if i["kind"] == "ParagraphComment"), None)
            params.append((c.get("param", ""), para_text(p) if p else ""))
        elif c["kind"] == "BlockCommandComment":
            p = next((i for i in c.get("inner", []) if i["kind"] == "ParagraphComment"), None)
            t = para_text(p) if p else ""
            if c.get("name") in ("return", "returns") and t: rets.append(t)
            elif c.get("name") in ("note", "warning", "remarks") and t: notes.append(t)
    if not summary and not params and not rets: return ""
    lines = []
    if summary:
        lines.append("<summary>"); lines += [escape(s) for s in summary[:1]]; lines.append("</summary>")
        if len(summary) > 1 or notes:
            lines.append("<remarks>"); lines += [escape(s) for s in summary[1:] + notes]; lines.append("</remarks>")
    for n, t in params: lines.append('<param name="%s">%s</param>' % (n, escape(t)))
    for t in rets: lines.append("<returns>%s</returns>" % escape(t))
    return "".join("%s/// %s\n" % (pad, l) for l in lines)

ANON = re.compile(r"\((?:anonymous|unnamed) at [^)]*\)")

def kids(layout, idx):
    if idx < 0: return [i for i, l in enumerate(layout.lines) if l[2] == 1]
    d,out = layout.lines[idx][2],[]
    for i in range(idx + 1, len(layout.lines)):
        if layout.lines[i][2] <= d: break
        if layout.lines[i][2] == d + 1: out.append(i)
    return out

def is_simple(rec):
    inner = rec.get("inner", [])
    return not any(m["kind"] == "RecordDecl" for m in inner) and not any(m.get("isBitfield") for m in inner if m["kind"] == "FieldDecl") and rec.get("tagUsed") != "union"

class Gen:
    def __init__(self, types):
        self.t = types
        self.pending = []

    def record(self, cname, rec, layout, idx, base, size=None, top=False):
        d = doc(rec, 4) if top else ""
        fields = [m for m in rec.get("inner", []) if m["kind"] == "FieldDecl" and m.get("name")]
        if is_simple(rec):
            body = "".join(doc(f, 8) + "        public %s %s;\n" % (self.t.cs(f["type"]["qualType"]), ident(f["name"])) for f in fields)
            return d + "    [StructLayout(LayoutKind.Sequential)]\n    public unsafe struct %s\n    {\n%s    }\n" % (cname, body)

        queue = [m for m in rec.get("inner", []) if m["kind"] == "RecordDecl"]
        members,bits=[],{}
        def walk(kid_list, scope_fields):
            for k in kid_list:
                off, bitr, _, text = layout.lines[k]
                if bitr is not None:
                    ctype, fname = text.rsplit(" ", 1)
                    bits.setdefault((off, self.t.cs(ctype)), []).append((fname, bitr[0], bitr[1])); continue
                m = ANON.search(text)
                if m:
                    inner = queue.pop(0)
                    named = text[m.end():].strip()
                    if not named:
                        sub_q = [x for x in inner.get("inner", []) if x["kind"] == "RecordDecl"]
                        queue[0:0] = sub_q
                        walk(kids(layout, k), [x for x in inner.get("inner", []) if x["kind"] == "FieldDecl" and x.get("name")])
                    else:
                        tname = "%s_%s" % (cname, named)
                        self.pending.append(self.record(tname, inner, layout, k, off))
                        members.append((named, tname, off - base, None))
                    continue
                tname, fname = text.rsplit(" ", 1)
                f = next((x for x in scope_fields if x["name"] == fname), None)
                if f is None: die("%s: layout member '%s' isn't a field in the header" % (cname, fname))
                members.append((fname, self.t.cs(f["type"]["qualType"]), off - base, f))
        walk(kids(layout, idx), fields)
        for (off, ct), items in bits.items(): members.append(("_bits%d" % off, ct, off - base, None))
        members.sort(key=lambda x: x[2])
        body = ""
        for fname, ct, off, f in members:
            body += (doc(f, 8) if f else "") + "        [FieldOffset(%d)] public %s %s;\n" % (off, ct, ident(fname))
        for (off, ct), items in bits.items():
            for fname, b0, b1 in items:
                mask = (1 << (b1 - b0 + 1)) - 1
                body += ("        public %s %s\n        {\n            readonly get => (%s)((_bits%d >> %d) & 0x%XU);\n"
                         "            set => _bits%d = (_bits%d & ~(0x%XU << %d)) | (((uint)value & 0x%XU) << %d);\n        }\n") % (ct, ident(fname), ct, off, b0, mask, off, off, mask, b0, mask, b0)
        attr = "[StructLayout(LayoutKind.Explicit%s)]" % (", Size = %d" % size if size else "")
        text = d + "    %s\n    public unsafe struct %s\n    {\n%s    }\n" % (attr, cname, body)
        return text

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=str, help="path to box3d checkout")
    parser.add_argument("output", type=str, nargs="?", help="output directory", default=None)
    args = parser.parse_args()

    root = args.root
    outdir = args.output or os.path.dirname(os.path.abspath(__file__))
    ast, layout_text, macro_text = load(root)
    layouts = layoutss(layout_text)
    types = Types(ast)
    gen = Gen(types)
    enum_src = ""
    for name, e in sorted(types.enums.items()):
        vals = []
        for c in e["inner"]:
            if c["kind"] != "EnumConstantDecl": continue
            ce = next((i for i in c.get("inner", []) if i["kind"] == "ConstantExpr"), None)
            v = int(ce["value"]) if ce else (vals[-1][1] + 1 if vals else 0)
            vals.append((c["name"], v, c))
        lo, hi = min((v for _, v, _ in vals), default=0), max((v for _, v, _ in vals), default=0)
        under = "int" if lo >= -2**31 and hi < 2**31 else "uint" if lo >= 0 and hi < 2**32 else "long" if lo >= -2**63 and hi < 2**63 else "ulong"
        flags = "    [Flags]\n" if False else ""
        body = "".join(doc(c, 8) + "        %s = %d,\n" % (ident(n), v) for n, v, c in vals)
        enum_src += doc(e, 4) + "    public enum %s : %s\n    {\n%s    }\n\n" % (name, under, body)
    struct_src, layout_rows = "", []
    for name, rec in sorted(types.records.items()):
        lay = layouts.get(name)
        if lay is None: die("no layout from clang for " + name)
        text = gen.record(name, rec, lay, -1, 0, size=lay.size, top=True)
        struct_src += "".join(p + "\n" for p in gen.pending) + text + "\n"
        gen.pending = []
        layout_rows.append((name, lay, rec))

    protos = {}
    for n in ast:
        if n["kind"] == "FunctionDecl" and n["name"].startswith("b3") and n.get("storageClass") != "static" and n["name"] not in NOT_EXPORTED:
            protos[n["name"]] = n
    fn_src = ""
    for name in sorted(protos):
        n = protos[name]
        q = n["type"]["qualType"]
        depth, end = 0, len(q) - 1
        for i in range(len(q) - 1, -1, -1):
            if q[i] == ")": depth += 1
            elif q[i] == "(":
                depth -= 1
                if depth == 0: end = i; break
        ret = types.cs(q[:end])
        params = [p for p in n.get("inner", []) if p["kind"] == "ParmVarDecl"]
        plist = ", ".join("%s %s" % (types.cs(p["type"]["qualType"]), ident(p.get("name") or "arg%d" % i)) for i, p in enumerate(params))
        fn_src += doc(n, 8) + "        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]\n        public static extern %s %s(%s);\n\n" % (ret, name, plist)
    for m in re.finditer(r"^#define (b3\w+) (b3\w+)$", macro_text, re.M):
        alias, target = m.groups()
        if target not in protos or alias in protos: continue
        n = protos[target]
        params = [p for p in n.get("inner", []) if p["kind"] == "ParmVarDecl"]
        q = n["type"]["qualType"]; depth, end = 0, len(q) - 1
        for i in range(len(q) - 1, -1, -1):
            if q[i] == ")": depth += 1
            elif q[i] == "(":
                depth -= 1
                if depth == 0: end = i; break
        ret = types.cs(q[:end])
        plist = ", ".join("%s %s" % (types.cs(p["type"]["qualType"]), ident(p.get("name") or "arg%d" % i)) for i, p in enumerate(params))
        args = ", ".join(ident(p.get("name") or "arg%d" % i) for i, p in enumerate(params))
        fn_src += doc(n, 8) + "        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n        public static %s %s(%s) => %s%s(%s);\n\n" % (ret, alias, plist, "" if ret == "void" else "", target, args)
    consts = {}
    for m in re.finditer(r"^#define (B3_\w+) (.+)$", macro_text, re.M): consts[m.group(1)] = m.group(2).strip()
    def evaluate(expr, seen=()):
        e = expr
        for _ in range(8):
            changed = False
            for k in list(re.findall(r"\bB3_\w+\b", e)):
                if k in consts and k not in seen: e = e.replace(k, "(" + consts[k] + ")"); changed = True
            if not changed: break
        e = re.sub(r"(\d+\.?\d*(?:[eE][-+]?\d+)?)[fF]\b", r"\1", e)
        e = re.sub(r"\b(0[xX][0-9a-fA-F]+|\d+)[uUlL]+\b", r"\1", e)
        if re.search(r"[A-Za-z_]", e.replace("0x", "").replace("e", "").replace("E", "")): return None
        try: return eval(e, {"__builtins__": {}}, {}) # pylint: disable=eval-used
        except Exception: return None
    const_src = ""
    for k in sorted(consts):
        raw = consts[k]
        v = evaluate(raw)
        if v is None or isinstance(v, bool) or not isinstance(v, (int, float)): continue
        if isinstance(v, float) or "." in raw:
            const_src += "    public const %s %s = %s;\n" % ("float" if re.search(r"[fF]\b", raw) else "double", k, repr(float(v)) + ("f" if re.search(r"[fF]\b", raw) else ""))
        elif -2**31 <= v < 2**31: const_src += "    public const int %s = %d;\n" % (k, v)
        elif 0 <= v < 2**64: const_src += "    public const %s %s = %d%s;\n" % ("ulong" if v >= 2**63 else "long", k, v, "UL" if v >= 2**63 else "L")
    arr_src = "".join("    [InlineArray(%d)]\n    public unsafe struct %s\n    {\n        private %s _element0;\n    }\n\n" % (n, name, elem) for name, (elem, n) in sorted(types.arrays.items()))
    def offsets_of(name, rec, lay):
        rows = []
        i = 0
        while i < len(lay.lines):
            off, bitr, d, text = lay.lines[i]
            if d == 1 and bitr is None and not re.search(r"\((?:anonymous|unnamed) at", text):
                rows.append((text.rsplit(" ", 1)[1], off))
            i += 1
        return rows
    chk = ""
    for name, lay, rec in layout_rows:
        chk += "            Size(errors, \"%s\", sizeof(%s), %d);\n" % (name, name, lay.size)
        simple = is_simple(rec)
        if simple:
            chk += "            { %s v = default; byte* b = (byte*)&v;\n" % name
            for fname, off in offsets_of(name, rec, lay):
                chk += "              Offset(errors, \"%s.%s\", (byte*)&v.%s - b, %d);\n" % (name, fname, ident(fname), off)
            chk += "            }\n"

    header = "// <auto-generated>\n// Made by generate.py from Box3D's headers. Don't edit this: change the generator, or the pin in natives/pins.sh, and run it again.\n// </auto-generated>\n#nullable enable\n#pragma warning disable CS1591, CS0649, CS8981, CA1069\n\nusing System.Runtime.CompilerServices;\nusing System.Runtime.InteropServices;\n\nnamespace %s;\n\n" % NAMESPACE
    header = f"""// <auto-generated>
// Made by generate.py from the Box3D headers.
// DON'T FUCKING TOUCH!!!
// Change the generator, or change the pin in natives/pin.sh, and re-run the generator.
// </auto-generated>
#nullable enable
#pragma warning disable CS1591, CS0649, CS8981, CA1069
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace {NAMESPACE};\n\n"""
    open(os.path.join(outdir, "Box3D.Types.g.cs"), "w", encoding="utf-8").write((header + enum_src + arr_src + struct_src).rstrip() + "\n")
    open(os.path.join(outdir, "Box3D.Native.g.cs"), "w", encoding="utf-8").write(header + "public static unsafe partial class %s\n{\n    public const string LibraryName = \"%s\";\n\n%s\n%s}\n" % (CLASS, LIBRARY, const_src, fn_src))
    open(os.path.join(outdir, "Box3D.Layout.g.cs"), "w", encoding="utf-8").write(header + "public static unsafe class Box3DLayout\n{\n    /// <summary>Compares the size and field offsets of generated structs to the C compiler's layout (empty means agreement).</summary>\n    public static List<string> Check()\n    {\n        var errors = new List<string>();\n%s        return errors;\n    }\n\n    private static void Size(List<string> e, string n, int actual, int expected) { if (actual != expected) e.Add($\"{n}: C# size {actual}, C size {expected}\"); }\n    private static void Offset(List<string> e, string n, long actual, long expected) { if (actual != expected) e.Add($\"{n}: C# offset {actual}, C offset {expected}\"); }\n}\n" % chk)
    print("%d structs, %d enums, %d functions, %d inline array types" % (len(types.records), len(types.enums), len(protos), len(types.arrays)))


if __name__ == "__main__": main()
