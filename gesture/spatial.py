"""Estimate a palm position in the shared camera frame by perspective fitting."""

from __future__ import annotations

import math
from collections.abc import Sequence
from statistics import fmean
from typing import Any

from gesture.protocol import Landmark

_PALM_POINTS = (0, 5, 9, 13, 17)
_HORIZONTAL_FOV = math.radians(70)


def palm_center_meters(
    image_points: Sequence[Any],
    world_points: Sequence[Any],
    width: int,
    height: int,
) -> Landmark | None:
    """Fit translation using MediaPipe's image-aligned, hand-local 3D palm points."""
    if len(image_points) != 21 or len(world_points) != 21 or width <= 0 or height <= 0:
        return None
    focal = 0.5 * width / math.tan(_HORIZONTAL_FOV / 2)
    center = world_points[9]
    rays, offsets, targets = [], [], []
    for index in _PALM_POINTS:
        image = image_points[index]
        point = world_points[index]
        if not (0 <= image.x <= 1 and 0 <= image.y <= 1):
            return None
        u = (image.x - 0.5) * width / focal
        v = (image.y - 0.5) * height / focal
        x, y, z = point.x - center.x, point.y - center.y, point.z - center.z
        if not (math.isfinite(x) and math.isfinite(y) and math.isfinite(z)):
            return None
        rays.append((u, v))
        offsets.append((x, y, z))
        targets.append((u * z - x, v * z - y))

    # From the pinhole projection, tx - u*tz = u*z - x (and likewise for ty).
    # Centering each equation eliminates tx and ty, leaving one depth to fit.
    avg_u, avg_v = (fmean(axis) for axis in zip(*rays, strict=True))
    spread = sum((u - avg_u) ** 2 + (v - avg_v) ** 2 for u, v in rays)
    if spread <= len(rays) * (0.012 * width / focal) ** 2:
        return None
    depth = (
        -sum(
            (u - avg_u) * tx + (v - avg_v) * ty
            for (u, v), (tx, ty) in zip(rays, targets, strict=True)
        )
        / spread
    )
    if not 0.15 <= depth <= 3.0:
        return None

    avg_x, avg_y = (fmean(axis) for axis in zip(*targets, strict=True))
    center_x, center_y = avg_x + avg_u * depth, avg_y + avg_v * depth
    error = 0.0
    for (u, v), (x, y, z) in zip(rays, offsets, strict=True):
        point_depth = z + depth
        if point_depth <= 0.10:
            return None
        error += ((center_x + x) / point_depth - u) ** 2 + (
            (center_y + y) / point_depth - v
        ) ** 2
    if error > (0.25**2) * spread:
        return None
    return Landmark(center_x, center_y, depth)
