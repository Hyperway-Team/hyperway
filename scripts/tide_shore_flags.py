"""Lay the sealed approach's actual flagstone courses along the cliff-side route."""

import numpy as np
from repair_tide_walkway import (
    SOURCE_ROAD,
    STATIONS,
    UP,
    N,
    S,
    array,
    clip,
    ease,
    mapped,
    register,
)


def route_sections(donor):
    """Intersect the two stone layers with survey planes to recover the registered banks."""
    triangles = []
    for part in donor.prims(SOURCE_ROAD):
        name = donor.doc["materials"][part["material"]]["name"]
        if not name.startswith(("TC05 ", "TC16 ")):
            continue
        pos = array(donor, part["attributes"]["POSITION"])
        index = array(donor, part["indices"]).reshape(-1, 3)
        vertices, indices = clip(pos, index, STATIONS[0, 0], STATIONS[-1, 0])
        v = register(vertices)
        ix = indices.reshape(-1, 3)
        tri = v[ix]
        normals = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
        upward = normals[:, 1] > 0.45 * np.linalg.norm(normals, axis=1)
        triangles.append(np.column_stack((v @ N, v @ S, v[:, 1]))[ix[upward]])
    tri = np.concatenate(triangles)
    low, high = tri[:, :, 0].min(axis=1), tri[:, :, 0].max(axis=1)
    ns = np.linspace(STATIONS[0, 1] + 0.002, STATIONS[-1, 1] - 0.002, 400)
    sections = []
    for n in ns:
        a = tri[(low < n) & (high > n)]
        b = np.roll(a, -1, axis=1)
        crosses = (a[:, :, 0] < n) != (b[:, :, 0] < n)
        a, b = a[crosses], b[crosses]
        points = a + (b - a) * ((n - a[:, 0]) / (b[:, 0] - a[:, 0]))[:, None]
        if not len(points):
            raise ValueError(f"No cliff road at survey station {n:.3f}")
        # The old stone depression and coping highs reappear in the laid courses;
        # retain the underlying grade here rather than copying surface noise twice.
        sections.append(
            [points[:, 1].min(), points[:, 1].max(), np.median(points[:, 2])]
        )
    bounds = np.asarray(sections)
    for j in range(3):
        values = np.pad(bounds[:, j], 3, mode="edge")
        bounds[:, j] = np.convolve(values, [1, 2, 3, 4, 3, 2, 1], mode="valid") / 16
    # Leave a buried scarf under the old approach. The original highest coping
    # stone is ~4 cm above its bed, including at the sides of this seam.
    grade = bounds[:, 2]
    blend = ease(4.86, 5.45, ns)
    grade[:] = blend * grade + (1 - blend) * -0.091
    return ns, bounds.T


def cross(a, b):
    return a[..., 0] * b[..., 1] - a[..., 1] * b[..., 0]


def course_corners(pos, faces):
    tri = pos[faces]
    top = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])[:, 1] > 0.0001
    corners = np.unique(tri[top].reshape(-1, 3), axis=0)
    if len(corners) != 4:
        raise ValueError("Expected the four intact corners of the original gravel bed")
    sides = corners[np.argsort(corners @ S)].reshape(2, 2, 3)
    sides = [pair[np.argsort(pair @ N)][:, [0, 2]] for pair in sides]
    return sides[0][0], sides[1][0], sides[0][1], sides[1][1]


def coordinates(points, corners):
    """Invert the original course's bilinear footprint, including its oblique joints."""
    a, b, c, d = corners
    ab, ac, twist = b - a, c - a, d - c - b + a
    p = points[:, [0, 2]] - a
    det = cross(ab, ac)
    u, t = cross(p, ac) / det, cross(ab, p) / det
    for _ in range(3):
        residual = p - u[:, None] * ab - t[:, None] * ac - (u * t)[:, None] * twist
        du, dt = ab + t[:, None] * twist, ac + u[:, None] * twist
        det = cross(du, dt)
        u += cross(residual, dt) / det
        t += cross(du, residual) / det
    return u, t


def original_courses(court):
    # In the sealed export each material primitive retains the authoring order:
    # 18 rows, each with two broad flags, two coping stones and one joint bed.
    groups = []
    for prim in court.prims(SOURCE_ROAD):
        attrs = prim["attributes"]
        pos = array(court, attrs["POSITION"]).astype(np.float64)
        normal = array(court, attrs["NORMAL"]).astype(np.float64)
        rows = np.array_split(array(court, prim["indices"]).reshape(-1, 3), 18)
        groups.append((prim["material"], pos, normal, rows))
    bed = next(
        g for g in groups if court.doc["materials"][g[0]]["name"].startswith("TC18 ")
    )
    corners = [course_corners(bed[1], indices) for indices in bed[3]]
    return groups, corners


def stone_uv(pos, indices):
    # Match the original Blender Metres UV projection on all faces. UV seams
    # are independent of shading seams and are kept when a road turns.
    tri = pos[indices]
    face = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    planes = np.abs(face).argmax(axis=1)
    ids, ix = np.unique((indices * 3 + planes[:, None]).ravel(), return_inverse=True)
    vertex, plane = ids // 3, ids % 3
    p = pos[vertex]
    u = np.where(plane == 0, -p[:, 2], p[:, 0])
    v = np.where(plane == 1, -p[:, 2], p[:, 1])
    return vertex, np.column_stack((u / 1.14, 1 - v / 1.14)), ix


def shore_paving(court, donor):
    ns, (land, water, grade) = route_sections(donor)
    centre = (land + water) * 0.5
    width = water - land
    arc = np.r_[0, np.cumsum(np.hypot(np.diff(ns), np.diff(centre)))]
    # Turn the transverse joints with the path. At the scarf they follow the
    # transverse joint direction of the old fan approach, then turn gradually.
    tangent = np.gradient(centre, ns)
    skew = tangent / np.sqrt(1 + tangent * tangent)
    skew = skew * ease(4.6, 8.8, ns) + 0.67 * (1 - ease(4.6, 8.8, ns))
    offset = skew * width * 0.5 * ease(ns[0], 4.2, ns) * (1 - ease(26.6, ns[-1], ns))
    # A widening bay must still have consecutive, non-overlapping stone rows.
    for i in range(1, len(offset)):
        limit = 0.65 * (arc[i] - arc[i - 1])
        offset[i] = np.clip(offset[i], offset[i - 1] - limit, offset[i - 1] + limit)
    q_left, q_right = arc - offset, arc + offset
    groups, corners = original_courses(court)
    lengths = [np.linalg.norm((c + d - a - b) * 0.5) for a, b, c, d in corners]
    widths = [np.linalg.norm((b + d - a - c) * 0.5) for a, b, c, d in corners]
    row_count = round(arc[-1] / np.mean(lengths))
    # Select among the actual original rows of similar width. Adjacent courses
    # keep their authored variations in fracture, offsets and centre joints.
    rng = np.random.default_rng(61329)
    order = []
    for distance in np.linspace(0, arc[-1], row_count, endpoint=False):
        target = np.interp(distance, arc, width)
        choices = sorted(range(18), key=lambda j: abs(widths[j] - target))
        candidates = [j for j in choices[:10] if j not in order[-5:]]
        order.append(int(rng.choice(candidates)))
    q = np.r_[0, np.cumsum(np.asarray(lengths)[order])]
    q *= arc[-1] / q[-1]
    result = []
    for material, all_pos, all_normals, rows in groups:
        positions, normals, faces = [], [], []
        count = 0
        for i, row in enumerate(order):
            ids, remap = np.unique(rows[row].ravel(), return_inverse=True)

            def warp(points, row=row, i=i):
                u, t = coordinates(points, corners[row])
                station = q[i] + t * (q[i + 1] - q[i])
                left_n = np.interp(station, q_left, ns)
                right_n = np.interp(station, q_right, ns)
                n = left_n * (1 - u) + right_n * u
                left = np.interp(n, ns, land)
                right = np.interp(n, ns, water)
                s = left + (right - left) * u
                z = np.interp(n, ns, grade) + points[:, 1]
                # The original bed lies 10.5 cm below the flags. Across the high
                # middle pool give the row a shallow crown so even the joints
                # stay dry. Ease back to the registered middle-fin contact.
                crown = 0.073 * ease(9.6, 11.1, n) * (1 - ease(15.95, 17.3, n))
                at_fin = ease(14.7, 15.34, n) * (1 - ease(15.65, 16.4, n))
                z += crown * (1 - at_fin * ease(0.72, 0.96, u))
                return n[:, None] * N + s[:, None] * S + z[:, None] * UP

            p, n = mapped(all_pos[ids], all_normals[ids], warp)
            vertices, uv, ix = stone_uv(p, remap.reshape(-1, 3))
            positions.append(np.column_stack((p[vertices], uv)))
            normals.append(n[vertices])
            faces.append(ix + count)
            count += len(vertices)
        p = np.concatenate(positions)
        result.append(
            dict(
                attributes={
                    "POSITION": court.append(
                        np.ascontiguousarray(p[:, :3], dtype="<f4"),
                        5126,
                        "VEC3",
                        34962,
                        True,
                    ),
                    "NORMAL": court.append(
                        np.concatenate(normals).astype("<f4"), 5126, "VEC3", 34962
                    ),
                    "TEXCOORD_0": court.append(
                        np.ascontiguousarray(p[:, 3:], dtype="<f4"), 5126, "VEC2", 34962
                    ),
                },
                indices=court.append(
                    np.concatenate(faces).astype("<u4"), 5125, "SCALAR", 34963
                ),
                material=material,
            )
        )
    return result
