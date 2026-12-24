# Generates the bridge frames of a siege tower docked at a diagonal wall (Pathfinding option
# EnableDiagonalSiegeTowerDocking) from the installed game's Vanilla body_siege_tower frames.
#
# Vanilla draws the deployed tower as two layers: the body in 8 directions (images 1..8) and the bridge
# in 4 axis directions only (images 122..153 = 8 deploy steps x 4, final 81..84; image N = sprite N-1).
# A diagonal dock has an odd facing, so its bridge needs 4 more directions x 9 steps = 36 frames.
#
# The bridge is a flat plank hinged at the tower front. Each Vanilla frame is the plane through the hinge
# spanned by the across vector b and the step's length vector a_k. Turning that plane by +45 degrees about
# the vertical axis is a plane-to-plane map, i.e. an exact 2D affine map of the sprite: M [b, a_k] = [b', a'_k].
# Facing f (odd) is generated from the Vanilla direction f-1. The plank gets longer by the extra distance of a
# diagonal wall (near edge 2.12 instead of 1.5 world units from the tower centre) and keeps its width (about
# 3 tiles), so it covers the wall tiles T-1, T0 and T+1 that the deck makes walkable.
#
# Usage (Python 3.12 with the AtlasBuilder dependencies, see Helpers/AtlasBuilder):
#   python -I -B generate_diagonal_bridge.py <game _Data dir> <output dir> [preview.png]
# Writes atlas.dds (BC7, rows flipped for the Script Extender loader) and atlas.json (rect origin bottom-left).
import json
import math
import sys
import tempfile
from pathlib import Path

WORKSPACE = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(WORKSPACE / "Helpers" / "AtlasBuilder" / ".deps"))
sys.path.insert(0, str(WORKSPACE / "Helpers" / "AtlasBuilder"))
import numpy as np  # noqa: E402
import UnityPy  # noqa: E402
from PIL import Image, ImageDraw  # noqa: E402
from atlas_builder.dds import encode_bc7, validate_bc7_pixels  # noqa: E402

GROUP = "body_siege_tower"
S_PX = 16.0          # screen px per world unit: X -> (2,1)*S_PX, Y -> (-2,1)*S_PX; hinge x = 2*1.5*S_PX (measured 50 px)
EXTRA_LENGTH = (2 * math.sqrt(2) - math.sqrt(2) / 2) - 1.5
# Visual length per view facing, tuned in game (user, 2026-12-20): towards the viewer (3) +50 %, sideways (1, 5) -30 %.
LENGTH_SCALE = {1: 0.7, 3: 1.5, 5: 0.7, 7: 1.0}
STEPS = 9            # 8 deploy steps, step 8 = final (Vanilla images 81..84)
PADDING = 4          # BC7 blocks never mix two frames
ATLAS_WIDTH = 1024


def export_vanilla(data_dir):
    env = UnityPy.load(str(Path(data_dir) / "resources.assets"))
    frames = {}
    for obj in env.objects:
        if obj.type.name != "Sprite":
            continue
        sprite = obj.read()
        name = str(getattr(sprite, "m_Name", ""))
        if not name.startswith(GROUP + "-"):
            continue
        frames[int(name.split("-")[1])] = (sprite.image.convert("RGBA"), (sprite.m_Pivot.x, sprite.m_Pivot.y),
                                           sprite.m_PixelsToUnits)
    if len(frames) != 153:
        raise SystemExit(f"expected 153 {GROUP} sprites, found {len(frames)}")
    return frames


def screen(u):
    return np.array([2 * (u[0] - u[1]), (u[0] + u[1])])


def rotate(v, degrees):
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    return np.array([v[0] * c - v[1] * s, v[0] * s + v[1] * c])


def direction(facing):
    return rotate(np.array([0.0, -1.0]), 45 * facing)


def anchored(frame):
    image, (px, py), _ = frame
    w, h = image.size
    return image, px * w, h - py * h


def opaque(image, ax, ay):
    alpha = np.asarray(image)[..., 3].astype(np.float64)
    ys, xs = np.nonzero(alpha > 8)
    return np.stack([xs - ax + 0.5, ys - ay + 0.5], 1), alpha[ys, xs]


def source_index(axis, step):
    return 80 + axis if step == STEPS - 1 else 121 + 4 * step + axis


def generate(vanilla):
    geometry = {}
    for facing in (0, 2, 4, 6):
        image, ax, ay = anchored(vanilla[80 + facing // 2])
        points, _ = opaque(image, ax, ay)
        u, v = direction(facing), rotate(direction(facing), 90)
        basis = np.stack([screen(u), screen(v)], 1)
        coords = np.linalg.solve(basis, points.T)
        a0, a1 = np.percentile(coords[0], 0.5), np.percentile(coords[0], 99.5)
        b0, b1 = np.percentile(coords[1], 0.5), np.percentile(coords[1], 99.5)
        geometry[facing] = dict(hinge=basis @ np.array([a0, (b0 + b1) / 2]), b=(b1 - b0) * screen(v),
                                length=a1 - a0, u=u, v=v)
    hinge_radius = np.mean([abs(geometry[f]["hinge"][0]) for f in (0, 2)]) / 2
    frames = []
    for facing in (1, 3, 5, 7):
        g = geometry[facing - 1]
        neighbour = geometry[(facing + 1) % 8]
        u_t, v_t = rotate(g["u"], 45), rotate(g["v"], 45)
        hinge_t = (g["hinge"] + neighbour["hinge"]) / 2 + (1 - math.cos(math.radians(45))) * hinge_radius * screen(u_t)
        stretch = (g["length"] + EXTRA_LENGTH * S_PX) / g["length"] * LENGTH_SCALE[facing]
        b_t = np.linalg.norm(g["b"]) / np.linalg.norm(screen(g["v"])) * screen(v_t)
        for step in range(STEPS):
            source = source_index((facing - 1) // 2, step)
            image, ax, ay = anchored(vanilla[source])
            points, weights = opaque(image, ax, ay)
            centroid = (points * weights[:, None]).sum(0) / weights.sum()
            a_k = 2 * (centroid - g["hinge"])
            lam, mu = np.linalg.solve(np.stack([screen(g["u"]), np.array([0.0, -1.0])], 1), a_k)
            a_t = lam * stretch * screen(u_t) + mu * np.array([0.0, -1.0])
            m = np.stack([b_t, a_t], 1) @ np.linalg.inv(np.stack([g["b"], a_k], 1))
            m_inv = np.linalg.inv(m)
            w, h = image.size
            corners = np.array([[-ax, -ay], [w - ax, -ay], [-ax, h - ay], [w - ax, h - ay]])
            mapped = (m @ (corners - g["hinge"]).T).T + hinge_t
            x0, y0 = np.floor(mapped.min(0)) - PADDING
            x1, y1 = np.ceil(mapped.max(0)) + PADDING
            out_w = int(math.ceil((x1 - x0) / 4) * 4)
            out_h = int(math.ceil((y1 - y0) / 4) * 4)
            c = g["hinge"] + m_inv @ (np.array([x0, y0]) - hinge_t) + np.array([ax, ay])
            premultiplied = np.asarray(image).astype(np.float64)
            premultiplied[..., :3] *= premultiplied[..., 3:4] / 255
            warped = np.asarray(Image.fromarray(premultiplied.round().astype(np.uint8), "RGBA").transform(
                (out_w, out_h), Image.AFFINE, (m_inv[0, 0], m_inv[0, 1], c[0], m_inv[1, 0], m_inv[1, 1], c[1]),
                resample=Image.BICUBIC)).astype(np.float64)
            alpha = warped[..., 3:4]
            rgb = np.where(alpha > 0, warped[..., :3] * 255 / np.maximum(alpha, 1), 0)
            result = Image.fromarray(np.concatenate([rgb.clip(0, 255), alpha], 2).round().astype(np.uint8), "RGBA")
            # Trim to the visible plank; the anchor (pixel -x0, -y0 of the warped canvas) moves with the crop.
            left, top, right, bottom = result.getbbox() or (0, 0, 4, 4)
            left, top = max(0, left - PADDING) // 4 * 4, max(0, top - PADDING) // 4 * 4
            right = min(out_w, int(math.ceil((right + PADDING) / 4) * 4))
            bottom = min(out_h, int(math.ceil((bottom + PADDING) / 4) * 4))
            result = result.crop((left, top, right, bottom))
            anchor_x, anchor_y = -x0 - left, -y0 - top
            crop_w, crop_h = result.size
            frames.append(dict(name=f"bridge-f{facing}-s{step}", facing=facing, step=step, image=result,
                               pivot=(anchor_x / crop_w, (crop_h - anchor_y) / crop_h), source=source))
    return frames


def pack(frames):
    x = y = row = 0
    for frame in frames:
        w, h = frame["image"].size
        if x + w > ATLAS_WIDTH:
            x, y, row = 0, y + row + PADDING, 0
        frame["top_left"] = (x, y)
        x += w + PADDING
        row = max(row, h)
    height = int(math.ceil((y + row) / 4) * 4)
    atlas = Image.new("RGBA", (ATLAS_WIDTH, height), (0, 0, 0, 0))
    for frame in frames:
        atlas.paste(frame["image"], frame["top_left"])
    return atlas


def preview(vanilla, frames, path):
    by_name = {f["name"]: f for f in frames}
    cell_w, cell_h = 420, 460
    sheet = Image.new("RGBA", (cell_w * STEPS, cell_h * 4), (90, 120, 90, 255))
    for row, facing in enumerate((1, 3, 5, 7)):
        for col in range(STEPS):
            cell = Image.new("RGBA", (cell_w, cell_h), (90, 120, 90, 255))
            ax, ay = cell_w // 2, 330
            body, (bpx, bpy), _ = vanilla[facing]
            bridge = by_name[f"bridge-f{facing}-s{col}"]
            layers = [(body, bpx, bpy), (bridge["image"], *bridge["pivot"])]
            if facing == 7:  # Vanilla draws the bridge behind the body for view facings 0, 6 and 7
                layers.reverse()
            for image, px, py in layers:
                w, h = image.size
                cell.alpha_composite(image, (int(round(ax - px * w)), int(round(ay - (h - py * h)))))
            ImageDraw.Draw(cell).text((4, 4), f"facing {facing} step {col}", fill=(255, 255, 255, 255))
            sheet.paste(cell, (col * cell_w, row * cell_h))
    sheet.save(path)


def main():
    data_dir, out_dir = Path(sys.argv[1]), Path(sys.argv[2])
    out_dir.mkdir(parents=True, exist_ok=True)
    vanilla = export_vanilla(data_dir)
    frames = generate(vanilla)
    atlas = pack(frames)
    (out_dir / "atlas.dds").unlink(missing_ok=True)  # texconv refuses to overwrite
    with tempfile.TemporaryDirectory() as temporary:
        source_png = Path(temporary) / "atlas.png"
        atlas.save(source_png)
        encode_bc7(source_png, out_dir / "atlas.dds")
        quality = validate_bc7_pixels(out_dir / "atlas.dds", atlas)
    manifest = dict(group=GROUP, pixelsPerUnit=vanilla[80][2], width=atlas.size[0], height=atlas.size[1], frames=[
        dict(name=f["name"], facing=f["facing"], step=f["step"], sourceSprite=f["source"],
             x=f["top_left"][0], y=atlas.size[1] - f["top_left"][1] - f["image"].size[1],
             w=f["image"].size[0], h=f["image"].size[1],
             pivotX=round(f["pivot"][0], 6), pivotY=round(f["pivot"][1], 6)) for f in frames])
    (out_dir / "atlas.json").write_bytes((json.dumps(manifest, indent=1) + "\n").replace("\n", "\r\n").encode("utf-8"))
    if len(sys.argv) > 3:
        preview(vanilla, frames, sys.argv[3])
    print(f"{len(frames)} frames, atlas {atlas.size[0]}x{atlas.size[1]}, BC7 mean error {quality['mean_error']:.2f}")


if __name__ == "__main__":
    main()
