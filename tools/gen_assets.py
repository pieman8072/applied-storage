"""Generate the assets for Applied Storage (textures, shapes, block/item types, recipes, lang, modicon).

Usage: python3 tools/gen_assets.py <repo_root>   (re-run after editing; do not hand-edit the generated files)

Keep in step with the C# code:
  * CELLS (size code, kilobytes) = StorageCells.Sizes in src/Storage/StorageCells.cs
  * cable connection states: letters n e s w u d in that order, "none" when unconnected = BlockCable.ConnCode
"""
import itertools, json, math, os, random, shutil, struct, sys, zlib

ROOT = sys.argv[1]
MODID = "appliedstorage"
A = os.path.join(ROOT, "assets", MODID)

CELLS = [("1k", 1, (90, 200, 90)), ("4k", 4, (230, 200, 60)), ("16k", 16, (90, 170, 240)), ("64k", 64, (220, 90, 220))]
FACES = "neswud"  # north east south west up down
CONN_STATES = ["none"] + ["".join(c for c, on in zip(FACES, bits) if on)
                          for bits in itertools.product([1, 0], repeat=6) if any(bits)]
assert len(CONN_STATES) == 64


def w(path, obj):
    full = os.path.join(A, path)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "w", encoding="utf-8") as f:
        json.dump(obj, f, indent=2, ensure_ascii=False)
        f.write("\n")


# ---------------------------------------------------------------- textures
def png_bytes(pixels):
    h = len(pixels); wd = len(pixels[0])
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in pixels)

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", wd, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def png(path, pixels, root=False):
    full = path if root else os.path.join(A, "textures", path + ".png")
    os.makedirs(os.path.dirname(full) or ".", exist_ok=True)
    with open(full, "wb") as f:
        f.write(png_bytes(pixels))


def clamp(v):
    return max(0, min(255, int(v)))


rng = random.Random(11)


def tex(fn, size=16):
    return [[fn(x, y) for x in range(size)] for y in range(size)]


def noisy(base, amt=8):
    d = rng.randint(-amt, amt)
    return (clamp(base[0] + d), clamp(base[1] + d), clamp(base[2] + d), 255)


DARK = (52, 54, 62)
FRAME = (88, 92, 102)
FLUIX = (150, 90, 220)
QUARTZ = (225, 228, 240)


def casing(x, y):
    """Dark machine casing with a lighter frame and rivets."""
    if x in (0, 15) or y in (0, 15):
        return noisy(FRAME, 4)
    if x in (1, 14) or y in (1, 14):
        return noisy((70, 73, 82), 3)
    if (x, y) in ((2, 2), (13, 2), (2, 13), (13, 13)):
        return (170, 172, 180, 255)
    return noisy(DARK, 5)


def controller(x, y):
    # casing with a glowing fluix diamond
    d = abs(x - 7.5) + abs(y - 7.5)
    if 3.5 <= d <= 5.5:
        g = 0.75 + 0.25 * math.sin(d * 2)
        return (clamp(FLUIX[0] * g + 40), clamp(FLUIX[1] * g + 40), clamp(FLUIX[2] * g + 30), 255)
    if d < 2:
        return (240, 230, 255, 255)
    return casing(x, y)


def drive_front(x, y):
    # 2 columns x 5 rows of bays
    if 2 <= x <= 13 and 1 <= y <= 14:
        col = 0 if x <= 7 else 1
        bx = x - (2 if col == 0 else 8)
        by = (y - 1) % 3
        if by == 2 or bx == 5:
            return noisy((30, 31, 36), 3)
        if bx == 4 and by == 0:
            return (90, 220, 120, 255)  # status light
        return noisy((70, 74, 84), 4)
    return casing(x, y)


def screen(grid=False):
    def f(x, y):
        if 2 <= x <= 13 and 2 <= y <= 11:
            if x in (2, 13) or y in (2, 11):
                return (25, 26, 30, 255)
            if grid and 4 <= x <= 9 and 4 <= y <= 9 and (x - 4) % 2 == 0 and (y - 4) % 2 == 0:
                return (200, 240, 255, 255)
            if grid and x == 11 and 6 <= y <= 7:
                return (200, 240, 255, 255)
            g = 0.55 + 0.45 * ((x + y * 3) % 7) / 7
            return (clamp(40 * g), clamp(150 * g), clamp(220 * g), 255)
        if 5 <= x <= 10 and y == 13:
            return (FLUIX[0], FLUIX[1], FLUIX[2], 255)
        return casing(x, y)
    return tex(f)


def cable(dense):
    def f(x, y):
        stripe = (x + y) % 4 == 0 if dense else False
        if stripe:
            return noisy((60, 40, 90), 4)
        g = 0.85 + 0.15 * math.sin((x * 0.8 + y * 0.5))
        base = (120, 70, 190) if dense else FLUIX
        return (clamp(base[0] * g), clamp(base[1] * g), clamp(base[2] * g), 255)
    return tex(f)


def flat(color, amt=8):
    return tex(lambda x, y: noisy(color, amt))


png("block/casing", tex(casing))
png("block/controller", tex(controller))
png("block/drive-front", tex(drive_front))
png("block/terminal-front", screen(False))
png("block/craftingterminal-front", screen(True))
png("block/cable-normal", cable(False))
png("block/cable-dense", cable(True))
# smart cables: the cable with dark grooves where the channel strands run; lit strands are a separate overlay
png("block/smartcable-normal", tex(lambda x, y: noisy((40, 34, 52), 4) if x % 4 in (1, 2) else (clamp(FLUIX[0] * 0.8), clamp(FLUIX[1] * 0.8), clamp(FLUIX[2] * 0.8), 255)))
png("block/smartcable-dense", tex(lambda x, y: noisy((34, 30, 46), 4) if x % 3 == 1 else (clamp(120 * 0.85), clamp(70 * 0.85), clamp(190 * 0.85), 255)))
STRAND_COLOURS = [(255, 255, 255), (255, 160, 40), (230, 70, 230), (90, 190, 255), (255, 235, 60), (120, 255, 80), (255, 120, 170), (80, 255, 230)]
for i, col in enumerate(STRAND_COLOURS):
    png(f"block/strand-{i}", tex(lambda x, y, col=col: (col[0], col[1], col[2], 255)))
png("block/cable-core", tex(lambda x, y: noisy((200, 200, 215), 6) if (x + y) % 3 else noisy((150, 150, 165), 4)))

png("item/housing", tex(lambda x, y: noisy((150, 154, 164), 5) if (x + y) % 6 else noisy((110, 114, 124), 4)))
png("item/quartz", tex(lambda x, y: noisy(QUARTZ, 10)))
png("item/gold", flat((230, 190, 60), 10))
png("item/circuit", tex(lambda x, y: (220, 190, 80, 255) if (x % 4 == 0 or y % 5 == 0) else noisy((40, 90, 50), 6)))
for code, _, col in CELLS:
    png(f"item/led-{code}", flat(col, 6))
    png(f"item/component-{code}", tex(lambda x, y, col=col: (col[0], col[1], col[2], 255) if (x % 4 == 1 or y % 4 == 1) else noisy((40, 90, 50), 6)))


# ---------------------------------------------------------------- shapes
def box(name, x1, y1, z1, x2, y2, z2, t, faces=None, skip=()):
    sx, sy, sz = x2 - x1, y2 - y1, z2 - z1
    tf = faces or {}

    def uv(u1, v1, du, dv):
        return [float(u1), float(v1), float(u1 + max(du, 0.5)), float(v1 + max(dv, 0.5))]
    uvs = {
        "north": uv(16 - x2, 16 - y2, sx, sy), "south": uv(x1, 16 - y2, sx, sy),
        "east": uv(16 - z2, 16 - y2, sz, sy), "west": uv(z1, 16 - y2, sz, sy),
        "up": uv(x1, z1, sx, sz), "down": uv(x1, 16 - z2, sx, sz),
    }
    el = {"name": name, "from": [float(x1), float(y1), float(z1)], "to": [float(x2), float(y2), float(z2)], "faces": {}}
    for f, u in uvs.items():
        if f in skip:
            continue
        el["faces"][f] = {"texture": "#" + tf.get(f, t), "uv": u}
    return el


def shape(textures, elements):
    return {"textureWidth": 16, "textureHeight": 16, "textures": textures, "elements": elements}


# a full block whose north face is the "front"
w("shapes/block/device.json", shape(
    {"front": f"{MODID}:block/casing", "side": f"{MODID}:block/casing"},
    [box("Body", 0, 0, 0, 16, 16, 16, "side", faces={"north": "front"})]))

# cables: a core plus one arm per face; the block variant picks the arms with selectiveElements
for kind, (lo, hi) in (("normal", (6, 10)), ("dense", (5, 11))):
    arms = {
        "N": (lo, lo, 0, hi, hi, lo), "S": (lo, lo, hi, hi, hi, 16),
        "W": (0, lo, lo, lo, hi, hi), "E": (hi, lo, lo, 16, hi, hi),
        "D": (lo, 0, lo, hi, lo, hi), "U": (lo, hi, lo, hi, 16, hi),
    }
    els = [box("Core", lo - 0.5, lo - 0.5, lo - 0.5, hi + 0.5, hi + 0.5, hi + 0.5, "core")]
    for n, c in arms.items():
        els.append(box(n, *c, "cable"))
    w(f"shapes/block/cable-{kind}.json", shape({"cable": f"{MODID}:block/cable-{kind}", "core": f"{MODID}:block/cable-core"}, els))


def strand_elements(lo, hi):
    """8 strands per arm (2 on each long side), named L{FACE}{i}; FACE = N E S W U D."""
    els = []
    arms = {
        "N": ("z", 0, lo), "S": ("z", hi, 16), "W": ("x", 0, lo), "E": ("x", hi, 16), "D": ("y", 0, lo), "U": ("y", hi, 16),
    }
    w_ = hi - lo
    centres = (lo + w_ * 0.3, lo + w_ * 0.7)
    t = 0.3
    for face, (axis, a1, a2) in arms.items():
        others = [a for a in "xyz" if a != axis]
        i = 0
        for side_axis in others:
            across = [a for a in others if a != side_axis][0]
            for top in (True, False):
                for c in centres:
                    lo_b, hi_b = (hi, hi + t) if top else (lo - t, lo)
                    box_ = {axis: (a1, a2), side_axis: (lo_b, hi_b), across: (c - 0.5, c + 0.5)}
                    if i < 8:
                        els.append(box(f"L{face}{i}", box_["x"][0], box_["y"][0], box_["z"][0],
                                       box_["x"][1], box_["y"][1], box_["z"][1], f"s{i}"))
                    i += 1
    return els


for kind, (lo, hi) in (("normal", (6, 10)), ("dense", (5, 11))):
    w(f"shapes/block/smartcable-lights-{kind}.json",
      shape({f"s{i}": f"{MODID}:block/strand-{i}" for i in range(8)}, strand_elements(lo, hi)))

# items
w("shapes/item/storagecell.json", shape({"housing": f"{MODID}:item/housing", "led": f"{MODID}:item/led-1k"}, [
    box("Body", 4, 0, 6, 12, 12, 10, "housing"),
    box("Led", 5, 9, 5.5, 11, 11, 6, "led"),
]))
w("shapes/item/cellhousing.json", shape({"housing": f"{MODID}:item/housing"}, [
    box("Body", 4, 0, 6, 12, 12, 10, "housing")]))
w("shapes/item/storagecomponent.json", shape({"chip": f"{MODID}:item/component-1k", "gold": f"{MODID}:item/gold"}, [
    box("Board", 3, 0, 3, 13, 1, 13, "chip"),
    box("Chip", 5, 1, 5, 11, 3, 11, "gold"),
]))
w("shapes/item/logicprocessor.json", shape({"chip": f"{MODID}:item/circuit", "quartz": f"{MODID}:item/quartz", "gold": f"{MODID}:item/gold"}, [
    box("Board", 3, 0, 3, 13, 1, 13, "chip"),
    box("Crystal", 6, 1, 6, 10, 3, 10, "quartz"),
    box("PinA", 3, 1, 4, 4, 1.5, 12, "gold"),
    box("PinB", 12, 1, 4, 13, 1.5, 12, "gold"),
]))

ITEM_T = {
    "guiTransform": {"translation": {"x": 0, "y": 1, "z": 0}, "rotation": {"x": -22, "y": -45, "z": 0},
                     "origin": {"x": 0.5, "y": 0.3, "z": 0.5}, "scale": 2.4},
    "groundTransform": {"origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": 2.5},
    "tpHandTransform": {"translation": {"x": -0.75, "y": -0.2, "z": -0.6}, "rotation": {"x": 0, "y": 0, "z": 0},
                        "origin": {"x": 0.5, "y": 0, "z": 0.5}, "scale": 0.8},
    "fpHandTransform": {"translation": {"x": 0, "y": 0.2, "z": 0}, "rotation": {"x": 0, "y": -30, "z": 0},
                        "origin": {"x": 0.5, "y": 0.2, "z": 0.5}, "scale": 2.2},
}
TAB = {"general": ["*"], MODID: ["*"]}
HANDBOOK = {"extraSections": [{"title": f"{MODID}:handbook-guide-title", "text": f"{MODID}:handbook-guide-text"}]}
METAL_SOUNDS = {"place": "game:block/anvil", "break": "game:block/anvil", "hit": "game:block/anvil"}
BLOCK_HELD = {
    "heldTpIdleAnimation": "holdbothhandslarge", "heldRightReadyAnimation": "heldblockready", "heldTpUseAnimation": "twohandplaceblock",
    "tpHandTransform": {"translation": {"x": -1.23, "y": -0.91, "z": -0.8}, "rotation": {"x": -2, "y": 25, "z": -78}, "scale": 0.4},
}
ROT = {"north": 0, "east": 270, "south": 180, "west": 90}

for sub in ("blocktypes", "itemtypes", "recipes"):
    shutil.rmtree(os.path.join(A, sub), ignore_errors=True)

# ---------------------------------------------------------------- blocks
w("blocktypes/controller.json", {
    "code": "controller", "class": "appliedstorage.NetworkDevice", "entityClass": "appliedstorage.Controller",
    "shape": {"base": f"{MODID}:block/device"},
    "textures": {"front": {"base": f"{MODID}:block/controller"}, "side": {"base": f"{MODID}:block/controller"}},
    "creativeinventory": TAB, "attributes": {"handbook": HANDBOOK, "appliedstorage": {"role": "controller"}},
    "blockmaterial": "Metal", "sounds": METAL_SOUNDS, "drawtype": "json",
    "sideopaque": {"all": True}, "sidesolid": {"all": True}, "resistance": 3,
    "lightHsv": [21, 4, 6], **BLOCK_HELD,
})
for code, ecls, front, role in (
        ("drive", "appliedstorage.Drive", "drive-front", "drive"),
        ("terminal", "appliedstorage.Terminal", "terminal-front", "terminal"),
        ("craftingterminal", "appliedstorage.CraftingTerminal", "craftingterminal-front", "terminal")):
    w(f"blocktypes/{code}.json", {
        "code": code, "class": "appliedstorage.NetworkDevice", "entityClass": ecls,
        "variantgroups": [{"code": "side", "states": list(ROT)}],
        "behaviors": [{"name": "HorizontalOrientable", "properties": {"dropBlockFace": "north"}}],
        "shapeByType": {f"*-{s}": {"base": f"{MODID}:block/device", "rotateY": r} for s, r in ROT.items()},
        "textures": {"front": {"base": f"{MODID}:block/{front}"}, "side": {"base": f"{MODID}:block/casing"}},
        "creativeinventory": {"general": ["*-north"], MODID: ["*-north"]},
        "attributes": {"handbook": HANDBOOK, "appliedstorage": {"role": role}},
        "blockmaterial": "Metal", "sounds": METAL_SOUNDS, "drawtype": "json",
        "sideopaque": {"all": True}, "sidesolid": {"all": True}, "resistance": 3, **BLOCK_HELD,
    })

for kind, (lo, hi) in (("normal", (6, 10)), ("dense", (5, 11))):
    sel = {"x1": lo / 16 - 0.03, "y1": lo / 16 - 0.03, "z1": lo / 16 - 0.03,
           "x2": hi / 16 + 0.03, "y2": hi / 16 + 0.03, "z2": hi / 16 + 0.03}
    shape_by_type = {}
    for st in CONN_STATES:
        elems = ["Core"] + [c.upper() for c in st if st != "none"]
        shape_by_type[f"*-{st}"] = {"base": f"{MODID}:block/cable-{kind}", "selectiveElements": elems}
    w(f"blocktypes/cable-{kind}.json", {
        "code": f"cable-{kind}", "class": "appliedstorage.Cable",
        "variantgroups": [{"code": "conn", "states": CONN_STATES}],
        "shapeByType": shape_by_type,
        "creativeinventory": {"general": ["*-none"], MODID: ["*-none"]},
        "attributes": {"handbook": HANDBOOK, "appliedstorage": {"role": "cable", "dense": kind == "dense"}},
        "drops": [{"type": "block", "code": f"{MODID}:cable-{kind}-none", "quantity": {"avg": 1}}],
        "blockmaterial": "Metal",
        "sounds": {"place": "game:block/chute", "break": "game:block/chute", "hit": "game:block/chute"},
        "drawtype": "json", "faceCullMode": "NeverCull", "emitSideAo": {"all": False},
        "sideopaque": {"all": False}, "sidesolid": {"all": False}, "lightAbsorption": 0, "resistance": 1,
        "collisionbox": sel, "selectionbox": sel,
        "guiTransform": {"rotation": {"x": -22, "y": -45, "z": 0}, "origin": {"x": 0.5, "y": 0.5, "z": 0.5}, "scale": 2.0},
    })

for kind, (lo, hi) in (("normal", (6, 10)), ("dense", (5, 11))):
    sel = {"x1": lo / 16 - 0.03, "y1": lo / 16 - 0.03, "z1": lo / 16 - 0.03,
           "x2": hi / 16 + 0.03, "y2": hi / 16 + 0.03, "z2": hi / 16 + 0.03}
    shape_by_type = {}
    for st in CONN_STATES:
        elems = ["Core"] + [c.upper() for c in st if st != "none"]
        shape_by_type[f"*-{st}"] = {"base": f"{MODID}:block/cable-{kind}", "selectiveElements": elems}
    textures = {"cable": {"base": f"{MODID}:block/smartcable-{kind}"}, "core": {"base": f"{MODID}:block/cable-core"}}
    for i in range(8):
        textures[f"s{i}"] = {"base": f"{MODID}:block/strand-{i}"}
    w(f"blocktypes/smartcable-{kind}.json", {
        "code": f"smartcable-{kind}", "class": "appliedstorage.Cable", "entityClass": "appliedstorage.SmartCable",
        "variantgroups": [{"code": "conn", "states": CONN_STATES}],
        "shapeByType": shape_by_type, "textures": textures,
        "creativeinventory": {"general": ["*-none"], MODID: ["*-none"]},
        "attributes": {"handbook": HANDBOOK, "appliedstorage": {"role": "cable", "dense": kind == "dense", "smart": True}},
        "drops": [{"type": "block", "code": f"{MODID}:smartcable-{kind}-none", "quantity": {"avg": 1}}],
        "blockmaterial": "Metal",
        "sounds": {"place": "game:block/chute", "break": "game:block/chute", "hit": "game:block/chute"},
        "drawtype": "json", "faceCullMode": "NeverCull", "emitSideAo": {"all": False},
        "sideopaque": {"all": False}, "sidesolid": {"all": False}, "lightAbsorption": 0, "resistance": 1,
        "collisionbox": sel, "selectionbox": sel,
        "guiTransform": {"rotation": {"x": -22, "y": -45, "z": 0}, "origin": {"x": 0.5, "y": 0.5, "z": 0.5}, "scale": 2.0},
    })

# ---------------------------------------------------------------- items
w("itemtypes/storagecell.json", {
    "code": "storagecell", "class": "appliedstorage.StorageCell", "maxstacksize": 1,
    "variantgroups": [{"code": "size", "states": [c for c, _, _ in CELLS]}],
    "shape": {"base": f"{MODID}:item/storagecell"},
    "texturesByType": {f"*-{c}": {"led": {"base": f"{MODID}:item/led-{c}"}} for c, _, _ in CELLS},
    "creativeinventory": TAB, "attributes": {"handbook": HANDBOOK}, **ITEM_T,
})
w("itemtypes/storagecomponent.json", {
    "code": "storagecomponent", "maxstacksize": 16,
    "variantgroups": [{"code": "size", "states": [c for c, _, _ in CELLS]}],
    "shape": {"base": f"{MODID}:item/storagecomponent"},
    "texturesByType": {f"*-{c}": {"chip": {"base": f"{MODID}:item/component-{c}"}} for c, _, _ in CELLS},
    "creativeinventory": TAB, "attributes": {"handbook": HANDBOOK}, **ITEM_T,
})
w("itemtypes/cellhousing.json", {
    "code": "cellhousing", "maxstacksize": 16, "shape": {"base": f"{MODID}:item/cellhousing"},
    "creativeinventory": TAB, "attributes": {"handbook": HANDBOOK}, **ITEM_T,
})
w("itemtypes/logicprocessor.json", {
    "code": "logicprocessor", "maxstacksize": 64, "shape": {"base": f"{MODID}:item/logicprocessor"},
    "creativeinventory": TAB, "attributes": {"handbook": HANDBOOK}, **ITEM_T,
})


# ---------------------------------------------------------------- recipes
def ing(kind, code, q=1):
    return {"type": kind, "code": code, "quantity": q}


def out(kind, code, q=1):
    return {"type": kind, "code": f"{MODID}:{code}", "quantity": q}


def shaped(pattern, ingredients, output):
    rows = pattern.split(",")
    return {"ingredientPattern": pattern, "ingredients": ingredients, "width": len(rows[0]), "height": len(rows), "output": output}


def shapeless(letters, ingredients, output):
    width = min(3, len(letters))
    rows = [letters[i:i + width].ljust(width, "_") for i in range(0, len(letters), width)]
    return {"ingredientPattern": ",".join(rows), "shapeless": True, "ingredients": ingredients,
            "width": width, "height": len(rows), "output": output}


Q = ing("item", "game:clearquartz")
CU = ing("item", "game:ingot-copper")
AU = ing("item", "game:ingot-gold")
AG = ing("item", "game:ingot-silver")
FE = ing("item", "game:ingot-iron")
ST = ing("item", "game:ingot-steel")
GLASS = ing("block", "game:glass-plain")
P = ing("item", f"{MODID}:logicprocessor")
CABLE = ing("block", f"{MODID}:cable-normal-none")
recipes = [
    shapeless("QCA", {"Q": Q, "C": CU, "A": AU}, out("item", "logicprocessor", 2)),
    shapeless("QC", {"Q": Q, "C": CU}, out("block", "cable-normal-none", 4)),
    shapeless("KKKKA", {"K": CABLE, "A": AU}, out("block", "cable-dense-none", 1)),
    shapeless("KQ", {"K": CABLE, "Q": Q}, out("block", "smartcable-normal-none", 1)),
    shapeless("KQ", {"K": ing("block", f"{MODID}:cable-dense-none"), "Q": Q}, out("block", "smartcable-dense-none", 1)),
    shapeless("SSSSA", {"S": ing("block", f"{MODID}:smartcable-normal-none"), "A": AU}, out("block", "smartcable-dense-none", 1)),
    shaped("IQI,Q_Q,III", {"I": FE, "Q": Q}, out("item", "cellhousing")),
    shaped("QCQ,CPC,QCQ", {"Q": Q, "C": CU, "P": P}, out("item", "storagecomponent-1k")),
    shaped("GKG,KPK,GKG", {"G": AU, "K": ing("item", f"{MODID}:storagecomponent-1k"), "P": P}, out("item", "storagecomponent-4k")),
    shaped("GKG,KPK,GKG", {"G": AG, "K": ing("item", f"{MODID}:storagecomponent-4k"), "P": P}, out("item", "storagecomponent-16k")),
    shaped("GKG,KPK,GKG", {"G": ST, "K": ing("item", f"{MODID}:storagecomponent-16k"), "P": P}, out("item", "storagecomponent-64k")),
    shaped("IQI,QPQ,IQI", {"I": FE, "Q": Q, "P": P}, out("block", "controller")),
    shaped("IKI,P_P,IKI", {"I": FE, "K": CABLE, "P": P}, out("block", "drive-north")),
    shaped("IGI,KPK,III", {"I": FE, "G": GLASS, "K": CABLE, "P": P}, out("block", "terminal-north")),
    shapeless("TPC", {"T": ing("block", f"{MODID}:terminal-north"), "P": P, "C": CU}, out("block", "craftingterminal-north")),
]
for code, _, _ in CELLS:
    recipes.append(shapeless("HK", {"H": ing("item", f"{MODID}:cellhousing"),
                                    "K": ing("item", f"{MODID}:storagecomponent-{code}")}, out("item", f"storagecell-{code}")))
w("recipes/grid/appliedstorage.json", recipes)

# ---------------------------------------------------------------- lang
lang = {
    "game:tabname-appliedstorage": "Applied Storage",
    "block-controller": "ME controller",
    "blockdesc-controller": "The heart of a storage network. Each controller lets the network carry many more channels; without one, a network can only run a handful of devices.",
    "block-drive-*": "ME drive",
    "blockdesc-drive-*": "Holds up to 10 storage cells. Everything stored in its cells is available to every terminal on the network.",
    "block-terminal-*": "ME terminal",
    "blockdesc-terminal-*": "Shows everything stored on the network. Click an item to take a stack, right-click for half, shift-click to put it in your inventory. Click with an item to store it.",
    "block-craftingterminal-*": "ME crafting terminal",
    "blockdesc-craftingterminal-*": "An ME terminal with a crafting grid. After each craft the grid refills itself from the network.",
    "block-cable-normal-*": "ME cable",
    "blockdesc-cable-normal-*": "Connects network devices. Carries 8 channels (by default).",
    "block-cable-dense-*": "ME dense cable",
    "blockdesc-cable-dense-*": "A bundle of cables that carries 32 channels (by default).",
    "block-smartcable-normal-*": "ME smart cable",
    "blockdesc-smartcable-normal-*": "A cable whose strands light up, one for each channel running through it (up to 8).",
    "block-smartcable-dense-*": "ME dense smart cable",
    "blockdesc-smartcable-dense-*": "A dense cable with 8 strands; each lights up for every 4 channels running through it (up to 32).",
    "info-cable-channels": "Channels: {0} / {1}",
    "info-cable-channels-nolimit": "Channels: {0}",
    "item-cellhousing": "Storage cell housing",
    "item-logicprocessor": "Logic processor",
    "itemdesc-logicprocessor": "A quartz circuit used in every network device.",
    "blockhelp-open": "Open",
    "slot-cells": "Storage cells",
    "slot-deposit": "Store",
    "dialog-search": "Search",
    "dialog-sort-name": "Sort: name",
    "dialog-sort-count": "Sort: amount",
    "dialog-clear": "Clear grid",
    "dialog-craft": "Crafting",
    "info-online": "Network: online",
    "info-nochannel": "Network: no free channel",
    "info-nonetwork": "Not connected to a network",
    "info-channels": "Channels in use: {0} on {1} devices",
    "info-channels-offline": "Devices without a channel: {0}",
    "info-channelmode": "Channel mode: {0}",
    "info-nocontroller": "No controller: at most {0} devices can work",
    "info-storage": "Storage: {0} / {1} bytes, {2} / {3} types",
    "info-cell-bytes": "{0} of {1} bytes used",
    "info-cell-types": "{0} of {1} item types",
    "info-cell-items": "{0} items stored",
    "status-online": "{0} item types, {1} items. {2} / {3} bytes used.",
    "status-offline": "This terminal has no channel: check the controller and cables.",
    "status-nonetwork": "This terminal is not connected to a network.",
    "status-nocells": "There are no storage cells you can use on this network.",
    "handbook-guide-title": "Applied Storage",
}
for code, kb, _ in CELLS:
    lang[f"item-storagecell-{code}"] = f"{code} ME storage cell"
    lang[f"itemdesc-storagecell-{code}"] = f"Stores {kb * 1024} bytes: up to 63 kinds of items, 8 items per byte. Each kind of item also takes {kb * 8} bytes. Put it in an ME drive."
    lang[f"item-storagecomponent-{code}"] = f"{code} storage component"
lang["handbook-guide-text"] = (
    "Applied Storage is a digital storage network.\n\n"
    "Building a network: place an ME controller and connect devices to it with ME cables. Cables connect to every "
    "network block next to them. An ME drive holds up to 10 storage cells, and an ME terminal shows everything in all "
    "of the network's cells.\n\n"
    "Storage cells: a cell holds up to 63 different kinds of items. Every kind uses a few bytes, and every 8 items use "
    "one more byte, so a 1k cell holds 8128 of one item, or fewer items when it holds many kinds. Bigger cells (4k, "
    "16k, 64k) hold 4, 16 and 64 times as much. A cell keeps its contents when you take it out of the drive.\n\n"
    "Terminal: click an item to take a stack, right-click to take half, shift-click to put a stack in your inventory. "
    "Click the grid with an item to store it (right-click stores one), or shift-click items from your inventory. The "
    "crafting terminal adds a 3x3 crafting grid that refills itself from the network after each craft.\n\n"
    "Channels: drives and terminals each need a channel. An ME cable carries 8 channels and a dense cable 32, and a "
    "controller sends up to 32 channels out of each side. A network without a controller can run at most 8 devices. "
    "The server can change or switch off channels in ModConfig/appliedstorage.json (ChannelMode: Default, X2, X3, X4 "
    "or Infinite).\n\n"
    "Smart cables work like the plain ones, but their strands light up to show how many channels run through them: "
    "one strand per channel on a smart cable, one strand per 4 channels on a dense smart cable. Look at a smart cable "
    "to read the exact number.")
w("lang/en.json", lang)


# ---------------------------------------------------------------- modicon (128x128)
def modicon(x, y):
    cx, cy = x - 64, y - 64
    d = abs(cx) + abs(cy)
    # fluix diamond ring and a bright core
    if 36 <= d <= 46:
        g = 0.75 + 0.25 * math.sin(d * 0.6)
        return (clamp(FLUIX[0] * g + 40), clamp(FLUIX[1] * g + 40), clamp(FLUIX[2] * g + 30), 255)
    if d < 16:
        return (240, 232, 255, 255)
    # cable cross
    if (abs(cx) <= 6 and abs(cy) > 46) or (abs(cy) <= 6 and abs(cx) > 46):
        return (FLUIX[0], FLUIX[1], FLUIX[2], 255)
    if x in (0, 1, 126, 127) or y in (0, 1, 126, 127):
        return FRAME + (255,)
    shade = 52 + ((x // 8 + y // 8) % 2) * 6
    return (shade, shade + 2, shade + 10, 255)


png(os.path.join(ROOT, "modicon.png"), [[modicon(x, y) for x in range(128)] for y in range(128)], root=True)
print("assets generated")
