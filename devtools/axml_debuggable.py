#!/usr/bin/env python3
"""
Insert android:debuggable="true" into a *compiled* binary AndroidManifest.xml (AXML),
offline, with no apktool. Written for catnip's MelonLoader-deadlock diagnosis: a debuggable
build is the unlock for run-as / lldb-server on a non-rooted Quest.

Approach: fully parse the AXML chunk stream into Python structures, mutate, and re-serialize
from scratch. De-risked by a byte-identical round-trip self-test (parse+serialize with no
mutation must reproduce the input exactly) before any mutation is trusted.

Usage:
    python axml_debuggable.py selftest <AndroidManifest.xml>
    python axml_debuggable.py patch    <in AndroidManifest.xml> <out AndroidManifest.xml>
"""
import sys, struct

RES_STRING_POOL = 0x0001
RES_XML_TYPE = 0x0003
RES_XML_START_NAMESPACE = 0x0100
RES_XML_END_NAMESPACE = 0x0101
RES_XML_START_ELEMENT = 0x0102
RES_XML_END_ELEMENT = 0x0103
RES_XML_CDATA = 0x0104
RES_XML_RESOURCE_MAP = 0x0180

UTF8_FLAG = 0x100
NO_REF = 0xFFFFFFFF

ANDROID_URI = "http://schemas.android.com/apk/res/android"
DEBUGGABLE_RESID = 0x0101000f
TYPE_INT_BOOLEAN = 0x12
TYPE_STRING = 0x03


def u16(b, o): return struct.unpack_from("<H", b, o)[0]
def u32(b, o): return struct.unpack_from("<I", b, o)[0]


class StringPool:
    def __init__(self, data):
        # data = full string pool chunk bytes
        typ, hdr, size = struct.unpack_from("<HHI", data, 0)
        assert typ == RES_STRING_POOL, typ
        self.flags = u32(data, 16)
        self.is_utf8 = bool(self.flags & UTF8_FLAG)
        string_count = u32(data, 8)
        style_count = u32(data, 12)
        strings_start = u32(data, 20)
        styles_start = u32(data, 24)
        offs = [u32(data, 28 + 4 * i) for i in range(string_count)]
        style_offs = [u32(data, 28 + 4 * string_count + 4 * i) for i in range(style_count)]
        self.strings = [self._decode(data, strings_start + o) for o in offs]
        # styles region: keep raw bytes verbatim (manifests almost never have styles)
        if style_count:
            end = size
            self.styles_raw = data[styles_start:end]
        else:
            self.styles_raw = b""
        self.style_offs = style_offs
        self.style_count = style_count

    def _decode(self, b, o):
        if self.is_utf8:
            # u8/u16 char-len, then u8/u16 byte-len, then bytes, then \0
            n_chars, o = self._u8len(b, o)
            n_bytes, o = self._u8len(b, o)
            raw = b[o:o + n_bytes]
            return raw.decode("utf-8")
        else:
            n, o = self._u16len(b, o)
            raw = b[o:o + n * 2]
            return raw.decode("utf-16-le")

    def _u8len(self, b, o):
        n = b[o]; o += 1
        if n & 0x80:
            n = ((n & 0x7f) << 8) | b[o]; o += 1
        return n, o

    def _u16len(self, b, o):
        n = u16(b, o); o += 2
        if n & 0x8000:
            n = ((n & 0x7fff) << 16) | u16(b, o); o += 2
        return n, o

    def _enc_u8len(self, n):
        if n > 0x7f:
            return bytes([0x80 | (n >> 8), n & 0xff])
        return bytes([n])

    def _enc_u16len(self, n):
        if n > 0x7fff:
            return struct.pack("<HH", 0x8000 | (n >> 16), n & 0xffff)
        return struct.pack("<H", n)

    def _encode(self, s):
        if self.is_utf8:
            raw = s.encode("utf-8")
            # char count = number of UTF-16 code units? AOSP uses UTF-16 length for chars.
            n_chars = len(s.encode("utf-16-le")) // 2
            return self._enc_u8len(n_chars) + self._enc_u8len(len(raw)) + raw + b"\x00"
        else:
            raw = s.encode("utf-16-le")
            return self._enc_u16len(len(s)) + raw + b"\x00\x00"

    def serialize(self):
        string_count = len(self.strings)
        encoded = [self._encode(s) for s in self.strings]
        offs = []
        acc = 0
        for e in encoded:
            offs.append(acc)
            acc += len(e)
        string_data = b"".join(encoded)
        # pad string data to 4-byte boundary
        pad = (-len(string_data)) % 4
        string_data_padded = string_data + b"\x00" * pad
        header_size = 28
        offs_table = struct.pack("<%dI" % string_count, *offs) if string_count else b""
        style_offs_table = struct.pack("<%dI" % self.style_count, *self.style_offs) if self.style_count else b""
        strings_start = header_size + len(offs_table) + len(style_offs_table)
        styles_start = (strings_start + len(string_data_padded)) if self.styles_raw else 0
        body = offs_table + style_offs_table + string_data_padded + self.styles_raw
        size = header_size + len(body)
        # pad chunk to 4-byte boundary
        chunk_pad = (-size) % 4
        head = struct.pack("<HHIIIIII", RES_STRING_POOL, header_size, size + chunk_pad,
                           string_count, self.style_count, self.flags, strings_start, styles_start)
        return head + body + b"\x00" * chunk_pad


class Chunk:
    """Generic chunk: keep raw bytes, expose stringref fields for remap by offset."""
    def __init__(self, typ, hdr, raw):
        self.typ = typ
        self.hdr = hdr
        self.raw = bytearray(raw)  # full chunk incl header

    # stringref field offsets per chunk type (offsets into self.raw)
    def stringref_offsets(self):
        t = self.typ
        offs = []
        if t in (RES_XML_START_NAMESPACE, RES_XML_END_NAMESPACE):
            offs += [16, 20]  # prefix, uri
        elif t == RES_XML_START_ELEMENT:
            offs += [8, 12, 16, 20]  # comment, ns, name  (8=lineNo? no)
            # layout: 0 hdr(8) | 8 lineNumber | 12 comment | 16 ns | 20 name |
            # 24 attrStart(u16) 26 attrSize(u16) 28 attrCount(u16) 30 id 32 class 34 style
            offs = [12, 16, 20]  # comment, ns, name (lineNumber at 8 is NOT a stringref)
            attr_count = u16(self.raw, 28)
            attr_start = u16(self.raw, 24)
            base = 16 + attr_start  # attrExt begins after the 16-byte XML node header
            for i in range(attr_count):
                a = base + i * 20
                offs += [a + 0, a + 4, a + 8]  # ns, name, rawValue
                # typed value string data at a+12: size(u16) res0(u8) type(u8) data(u32)
                dtype = self.raw[a + 8 + 4 + 3]  # a+15
                if dtype == TYPE_STRING:
                    offs.append(a + 16)  # data is a stringref
        elif t == RES_XML_END_ELEMENT:
            offs += [12, 16]  # ns, name
        elif t == RES_XML_CDATA:
            offs += [12]  # data (stringref) ; typed value follows
            dtype = self.raw[8 + 4 + 4 + 3]
            if dtype == TYPE_STRING:
                offs.append(8 + 4 + 4 + 4)
        return offs

    def remap_strings(self, insert_at):
        for o in self.stringref_offsets():
            v = u32(self.raw, o)
            if v != NO_REF and v >= insert_at:
                struct.pack_into("<I", self.raw, o, v + 1)


def parse(data):
    typ, hdr, size = struct.unpack_from("<HHI", data, 0)
    assert typ == RES_XML_TYPE, "not AXML: type=0x%x" % typ
    assert size == len(data), "size %d != file %d" % (size, len(data))
    pool = None
    resmap = None
    chunks = []  # list of ("pool"|"resmap"|Chunk)
    order = []
    o = 8
    while o < len(data):
        ctyp, chdr, csize = struct.unpack_from("<HHI", data, o)
        cbytes = data[o:o + csize]
        if ctyp == RES_STRING_POOL:
            pool = StringPool(cbytes)
            order.append(("pool", None))
        elif ctyp == RES_XML_RESOURCE_MAP:
            n = (csize - chdr) // 4
            resmap = [u32(cbytes, chdr + 4 * i) for i in range(n)]
            order.append(("resmap", None))
        else:
            order.append(("chunk", Chunk(ctyp, chdr, cbytes)))
        o += csize
    return pool, resmap, order


def serialize(pool, resmap, order):
    out = bytearray(b"\x00" * 8)
    for kind, obj in order:
        if kind == "pool":
            out += pool.serialize()
        elif kind == "resmap":
            n = len(resmap)
            head = struct.pack("<HHI", RES_XML_RESOURCE_MAP, 8, 8 + 4 * n)
            out += head + struct.pack("<%dI" % n, *resmap)
        else:
            out += bytes(obj.raw)
    struct.pack_into("<HHI", out, 0, RES_XML_TYPE, 8, len(out))
    return bytes(out)


def find_app_element(order):
    # need the element whose name string == "application"; return chunk + attr region info
    return None  # resolved in patch() using pool


def patch(data):
    pool, resmap, order = parse(data)
    R = len(resmap)  # boundary of the attribute-name (resid-mapped) region
    android_uri_idx = pool.strings.index(ANDROID_URI)

    # Prefer reusing an existing, correctly-mapped "debuggable" attribute-name string.
    # (aapt commonly leaves it in the pool even when unused — as in KTaNE's manifest.)
    debuggable_idx = None
    if "debuggable" in pool.strings:
        i = pool.strings.index("debuggable")
        if i < R and resmap[i] == DEBUGGABLE_RESID:
            debuggable_idx = i
        else:
            raise SystemExit("'debuggable' exists but is not a mapped attribute name "
                             "(idx %d, R=%d, resid=%s)" %
                             (i, R, hex(resmap[i]) if i < R else "n/a"))
    if debuggable_idx is None:
        # Fallback: insert a new attribute-name string + resid at index R and shift refs.
        pool.strings.insert(R, "debuggable")
        resmap.insert(R, DEBUGGABLE_RESID)
        debuggable_idx = R
        if android_uri_idx >= R:
            android_uri_idx += 1
        for kind, obj in order:
            if kind == "chunk":
                obj.remap_strings(R)

    app_name_idx = pool.strings.index("application")
    patched = False
    for kind, obj in order:
        if kind != "chunk" or obj.typ != RES_XML_START_ELEMENT:
            continue
        if u32(obj.raw, 20) != app_name_idx:
            continue
        attr = struct.pack("<IIIHBBI",
                           android_uri_idx,      # ns
                           debuggable_idx,       # name
                           NO_REF,               # rawValue (none)
                           8,                    # Res_value size
                           0,                    # res0
                           TYPE_INT_BOOLEAN,     # dataType
                           0xFFFFFFFF)           # data = true
        attr_start = u16(obj.raw, 24)
        attr_count = u16(obj.raw, 28)
        base = 16 + attr_start
        # If android:debuggable is already declared (KTaNE's manifest has it =false),
        # just flip its Res_value to true — no insertion, no re-index, no size change.
        existing = next((i for i in range(attr_count)
                         if u32(obj.raw, base + i * 20 + 4) == debuggable_idx), None)
        if existing is not None:
            a = base + existing * 20
            struct.pack_into("<BBI", obj.raw, a + 14, 0, TYPE_INT_BOOLEAN, 0xFFFFFFFF)
            patched = True
            break
        # insert in resid-sorted position among existing attrs
        insert_i = attr_count
        for i in range(attr_count):
            nm = u32(obj.raw, base + i * 20 + 4)
            rid = resmap[nm] if nm < len(resmap) else 0xFFFFFFFF
            if rid > DEBUGGABLE_RESID:
                insert_i = i
                break
        ins_off = base + insert_i * 20
        obj.raw[ins_off:ins_off] = attr
        struct.pack_into("<H", obj.raw, 28, attr_count + 1)
        # ResXMLTree_attrExt id/class/style are 1-based attr indices; shift if past insert
        for foff in (30, 32, 34):
            idx1 = u16(obj.raw, foff)
            if idx1 != 0 and (idx1 - 1) >= insert_i:
                struct.pack_into("<H", obj.raw, foff, idx1 + 1)
        struct.pack_into("<I", obj.raw, 4, u32(obj.raw, 4) + 20)  # chunk size += 20
        patched = True
        break
    if not patched:
        raise SystemExit("no <application> start element found")
    return serialize(pool, resmap, order)


def main():
    mode = sys.argv[1]
    if mode == "selftest":
        data = open(sys.argv[2], "rb").read()
        pool, resmap, order = parse(data)
        rt = serialize(pool, resmap, order)
        if rt == data:
            print("ROUND-TRIP OK: byte-identical (%d bytes)" % len(data))
            print("resmap count R =", len(resmap), " stringCount =", len(pool.strings),
                  " utf8 =", pool.is_utf8)
        else:
            # report first diff
            n = min(len(rt), len(data))
            for i in range(n):
                if rt[i] != data[i]:
                    print("ROUND-TRIP DIFF at byte %d: orig=%02x new=%02x (lens %d vs %d)"
                          % (i, data[i], rt[i], len(data), len(rt)))
                    break
            else:
                print("ROUND-TRIP length diff: orig=%d new=%d" % (len(data), len(rt)))
            sys.exit(1)
    elif mode == "patch":
        data = open(sys.argv[2], "rb").read()
        out = patch(data)
        open(sys.argv[3], "wb").write(out)
        print("PATCHED -> %s (%d -> %d bytes)" % (sys.argv[3], len(data), len(out)))
    else:
        print(__doc__); sys.exit(2)


if __name__ == "__main__":
    main()
