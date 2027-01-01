"""Read the Module and Assembly identities from a managed PE without loading it."""

import struct
import uuid

# ECMA-335 II.22 table layouts through Assembly. An integer is a table
# index, and a tuple is a coded index with its tag width and target tables.
TYPE = (2, 2, 1, 27)
TABLES = (
    ("2", "s", "g", "g", "g"), ((2, 0, 26, 35, 1), "s", "s"), ("4", "s", "s", TYPE, 4, 6),
    (4,), "2sb", (6,), ("422sb", 8), (8,), "22s", (2, TYPE),
    ((3, 2, 1, 26, 6, 27), "s", "b"), ("2", (2, 4, 8, 23), "b"),
    ((5, 6, 4, 1, 2, 8, 9, 10, 0, 14, 23, 20, 17, 26, 27, 32,
      35, 38, 39, 40, 42, 44, 43), (3, 6, 10), "b"),
    ((1, 4, 8), "b"), ("2", (2, 2, 6, 32), "b"), ("24", 2),
    ("4", 4), "b", (2, 20), (20,), ("2s", TYPE), (2, 23), (23,),
    "2sb", ("2", 6, (1, 20, 23)), (2, (1, 6, 10), (1, 6, 10)),
    "s", "b", ("2", (1, 4, 6), "s", 26), ("4", 4), "44", "4",
)


def locate_metadata(data):
    pe, = struct.unpack_from("<I", data, 60)
    if data[:2] != b"MZ" or data[pe:pe + 4] != b"PE\0\0":
        raise ValueError("invalid PE signature")
    section_count, = struct.unpack_from("<H", data, pe + 6)
    optional_size, = struct.unpack_from("<H", data, pe + 20)
    optional = pe + 24
    magic, = struct.unpack_from("<H", data, optional)
    directories = {0x10B: 96, 0x20B: 112}[magic]
    cli_rva, = struct.unpack_from("<I", data, optional + directories + 14 * 8)
    sections = [
        struct.unpack_from("<III", data, optional + optional_size + index * 40 + 12)
        for index in range(section_count)
    ]

    def offset(rva):
        for address, size, start in sections:
            if address <= rva < address + size:
                return start + rva - address
        raise ValueError(f"RVA 0x{rva:x} has no file backing")

    metadata_rva, size = struct.unpack_from("<II", data, offset(cli_rva) + 8)
    start = offset(metadata_rva)
    return data[start:start + size]


def metadata_streams(metadata):
    if metadata[:4] != b"BSJB":
        raise ValueError("invalid CLI metadata signature")
    version_size, = struct.unpack_from("<I", metadata, 12)
    end = (16 + version_size + 3) & ~3
    count, = struct.unpack_from("<H", metadata, end + 2)
    cursor = end + 4
    streams = {}
    for _ in range(count):
        start, size = struct.unpack_from("<II", metadata, cursor)
        terminator = metadata.index(b"\0", cursor + 8)
        name = metadata[cursor + 8:terminator].decode("ascii")
        streams[name] = metadata[start:start + size]
        cursor = (terminator + 4) & ~3
    return streams


def column_width(column, rows, heaps):
    if isinstance(column, str):
        return sum(heaps.get(field, int(field) if field.isdigit() else 0) for field in column)
    if isinstance(column, int):
        return 4 if rows[column] >= 65536 else 2
    bits, *targets = column
    return 4 if any(rows[table] >= 65536 >> bits for table in targets) else 2


def table_counts(tables):
    valid, = struct.unpack_from("<Q", tables, 8)
    rows = [0] * 64
    cursor = 24
    for table in range(64):
        if (valid >> table) & 1:
            rows[table], = struct.unpack_from("<I", tables, cursor)
            cursor += 4
    return rows, cursor


class Metadata:
    def __init__(self, data):
        self.streams = metadata_streams(locate_metadata(data))
        self.tables = self.streams.get("#~", self.streams.get("#-"))
        self.heaps = {
            name: 4 if self.tables[6] & flag else 2
            for name, flag in zip("sgb", (1, 2, 4))
        }
        self.counts, cursor = table_counts(self.tables)
        self.layouts = []
        assembly = ("4", "2", "2", "2", "2", "4", "b", "s", "s")
        for count, columns in zip(self.counts, (*TABLES, assembly)):
            widths = [column_width(column, self.counts, self.heaps) for column in columns]
            self.layouts.append((cursor, widths))
            cursor += count * sum(widths)

    def row(self, table, index):
        if not 1 <= index <= self.counts[table]:
            raise ValueError(f"invalid metadata row {table}:{index}")
        start, widths = self.layouts[table]
        cursor = start + (index - 1) * sum(widths)
        fields = []
        for width in widths:
            fields.append(int.from_bytes(self.tables[cursor:cursor + width], "little"))
            cursor += width
        return fields

    def rows(self, table):
        return (self.row(table, index) for index in range(1, self.counts[table] + 1))

    def string(self, index):
        strings = self.streams["#Strings"]
        return strings[index:strings.index(b"\0", index)].decode("utf-8")

    def blob(self, index):
        blobs = self.streams["#Blob"]
        size, start = compressed_length(blobs, index)
        if start + size > len(blobs):
            raise ValueError("truncated metadata blob")
        return blobs[start:start + size]

    def type_ref(self, coded, tag_bits=2):
        if coded & ((1 << tag_bits) - 1) != 1:
            return None
        _, name, namespace = self.row(1, coded >> tag_bits)
        return self.string(namespace), self.string(name)


def assembly_identity(data):
    metadata = Metadata(data)
    if metadata.counts[0] != 1 or metadata.counts[32] != 1:
        raise ValueError("expected exactly one Module and Assembly row")

    mvid_index = metadata.row(0, 1)[2]
    guids = metadata.streams["#GUID"]
    mvid = uuid.UUID(bytes_le=guids[(mvid_index - 1) * 16:mvid_index * 16])
    assembly = metadata.row(32, 1)
    return metadata.string(assembly[7]), str(mvid), ".".join(map(str, assembly[1:5]))


def compressed_length(data, start):
    leading = data[start]
    if leading < 0x80:
        return leading, start + 1
    if leading < 0xC0:
        return int.from_bytes(data[start:start + 2], "big") & 0x3FFF, start + 2
    if leading < 0xE0:
        return int.from_bytes(data[start:start + 4], "big") & 0x1FFFFFFF, start + 4
    raise ValueError("invalid compressed metadata length")


def attribute_strings(metadata, signature, index, count):
    if metadata.blob(signature) != bytes((0x20, count, 1, *([0x0E] * count))):
        raise ValueError("unexpected attribute constructor signature")
    blob = metadata.blob(index)
    if not blob.startswith(b"\x01\x00"):
        raise ValueError("invalid custom attribute prolog")
    values = []
    cursor = 2
    for _ in range(count):
        length, start = compressed_length(blob, cursor)
        cursor = start + length
        values.append(blob[start:cursor].decode("utf-8"))
    if blob[cursor:] != b"\0\0":
        raise ValueError("invalid custom attribute trailer")
    return tuple(values)


def attributes(metadata, owner, wanted):
    found = {name: [] for name in wanted}
    for parent, constructor, blob in metadata.rows(12):
        if parent != owner or constructor & 7 != 3:
            continue
        member, name_index, signature = metadata.row(10, constructor >> 3)
        name = metadata.type_ref(member, tag_bits=3)
        if name in wanted and metadata.string(name_index) == ".ctor":
            found[name].append(attribute_strings(metadata, signature, blob, wanted[name]))
    return found


def plugin_attributes(data):
    """Read BepInEx entry types and loader attributes directly from PE metadata."""
    metadata = Metadata(data)
    wanted = {("BepInEx", "BepInPlugin"): 3, ("BepInEx", "BepInDependency"): 2}
    entries = []
    for index, (flags, _, _, base, _, _) in enumerate(metadata.rows(2), start=1):
        attrs = attributes(metadata, (index << 5) | 3, wanted)
        if metadata.type_ref(base) != ("BepInEx", "BaseUnityPlugin"):
            if any(attrs.values()):
                raise ValueError("BepInEx attributes on a non-entry type")
            continue
        if flags & 7 != 1 or flags & 0x80:
            raise ValueError("expected a public, concrete plugin entry")
        entries.append(tuple(attrs.values()))
    return entries


def assembly_metadata(data):
    metadata = Metadata(data)
    key = ("System.Reflection", "AssemblyMetadataAttribute")
    return attributes(metadata, (1 << 5) | 14, {key: 2})[key]
