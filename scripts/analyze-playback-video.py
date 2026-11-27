"""Measure rendered chart motion in a desktop recording without changing the app."""
import argparse
import csv
import json
from pathlib import Path

import cv2
import numpy as np


def displacement(previous, current):
    # Compare multiple lane interiors, excluding the fixed judgment-line band.
    errors = []
    for shift in range(-32, 33):
        rows = np.arange(35, len(previous) - 35)
        destination = rows + shift
        keep = ((rows < 660) | (rows > 710)) & ((destination < 660) | (destination > 710))
        a = previous[rows[keep]]
        b = current[destination[keep]]
        errors.append(np.mean((a - b) ** 2))
    best = int(np.argmin(errors))
    fraction = 0.0
    if 0 < best < len(errors) - 1:
        a, b, c = errors[best - 1:best + 2]
        if a - 2 * b + c > 1e-8:
            fraction = .5 * (a - c) / (a - 2 * b + c)
    return best - 32 + fraction, float(errors[best])


def note_centers(profile):
    detections = []
    for channel in range(profile.shape[1]):
        raw = profile[:, channel] - np.percentile(profile[:, channel], 15)
        mask = (raw > 30).astype(np.uint8)
        mask[655:720] = 0
        count, labels, stats, centers = cv2.connectedComponentsWithStats(mask[:, None], 8)
        for label in range(1, count):
            start, height = stats[label, cv2.CC_STAT_TOP], stats[label, cv2.CC_STAT_HEIGHT]
            if not 5 <= height <= 30 or start < 30 or start + height > len(raw) - 30:
                continue
            rows = np.arange(start - 3, start + height + 3)
            weights = np.maximum(0, raw[rows])
            centroid = float(np.dot(rows, weights) / weights.sum())
            variance = float(np.dot((rows - centroid) ** 2, weights) / weights.sum())
            detections.append((channel, centroid, variance))
    return detections


def center_displacement(previous, current, approximate):
    differences = []
    for channel, y, variance in previous:
        matches = [(yy - y, vv - variance) for cc, yy, vv in current
                   if cc == channel and abs(yy - y - approximate) < 5]
        if len(matches) == 1:
            differences.append(matches[0])
    return (float(np.median([p[0] for p in differences])), len(differences),
            float(np.median([p[1] for p in differences]))) if differences else (float("nan"), 0, float("nan"))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("video")
    parser.add_argument("--out", default="artifacts/video-jitter")
    args = parser.parse_args()
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    capture = cv2.VideoCapture(args.video)
    if not capture.isOpened():
        raise RuntimeError("Video could not be decoded")
    fps = capture.get(cv2.CAP_PROP_FPS)
    metadata = {"width": int(capture.get(3)), "height": int(capture.get(4)), "fps": fps,
                "frames": int(capture.get(7))}
    previous_notes = previous_grid = previous_bar = previous_centers = None
    measurements = []
    profiles = []
    frame_index = 0
    while True:
        ok, frame = capture.read()
        if not ok:
            break
        gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY).astype(np.float32)
        # The supplied recording is 1920x1080 with chart at x=0..1162/y=107..1022.
        raw_notes = np.stack([gray[130:1000, a:b].mean(axis=1)
                             for a, b in [(185, 220), (242, 265), (295, 325), (350, 390)]], axis=1)
        notes = np.maximum(0, raw_notes - 65)
        centers = note_centers(raw_notes)
        grid = gray[130:1000, 630:860].mean(axis=1)[:, None]
        bar = frame[160:990, 1166:1187].astype(np.float32)
        if previous_notes is not None:
            delta, error = displacement(previous_notes, notes)
            grid_delta, grid_error = displacement(previous_grid, grid)
            centroid_delta, matched, variance_delta = center_displacement(previous_centers, centers, delta)
            measurements.append((frame_index, frame_index / fps, delta, error,
                                 grid_delta, grid_error,
                                 float(np.mean(np.abs(notes - previous_notes))),
                                 float(np.mean(np.abs(bar - previous_bar))), centroid_delta, matched, variance_delta))
        profiles.append(notes)
        previous_notes, previous_grid, previous_bar, previous_centers = notes, grid, bar, centers
        frame_index += 1
    capture.release()
    data = np.array(measurements)
    with (out / "motion.csv").open("w", newline="", encoding="utf-8") as file:
        writer = csv.writer(file)
        writer.writerow(["frame", "seconds", "note_dy", "note_error", "grid_dy", "grid_error",
                         "notes_change", "scrollbar_change", "centroid_dy", "matched_notes", "variance_change"])
        writer.writerows(measurements)
    np.savez_compressed(out / "motion.npz", data=data, profiles=np.array(profiles))
    active = data[data[:, 2] > 3]
    start, end = active[0, 1] + .2, active[-1, 1] - .2
    moving = data[(data[:, 1] >= start) & (data[:, 1] <= end)]
    delta = moving[:, 8]
    metadata.update({"decoded_frames": frame_index, "duration": frame_index / fps,
                     "motion_analysis_seconds": [start, end], "note_displacement_percentiles": {
                         str(p): float(np.percentile(delta, p)) for p in [0, 5, 25, 50, 75, 95, 100]},
                     "mean_displacement": float(np.mean(delta)), "std_displacement": float(np.std(delta)),
                     "stalled_frames_below_0.3px": int(np.sum(abs(delta) < .3)),
                     "backward_frames_above_0.3px": int(np.sum(delta < -.3)),
                     "large_steps_above_1.5_mean": int(np.sum(delta > 1.5 * np.mean(delta))),
                     "scrollbar_change_frames_above_0.1": int(np.sum(moving[:, 7] > .1))})
    (out / "summary.json").write_text(json.dumps(metadata, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(metadata, indent=2, ensure_ascii=False))
    print("First 80 displacements:", np.round(delta[:80], 2).tolist())
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    fig, axes = plt.subplots(3, 1, figsize=(12, 9), constrained_layout=True)
    axes[0].plot(moving[:, 1], moving[:, 8], linewidth=.7, label="Note centroids")
    axes[0].axhline(np.mean(delta), color="black", linestyle="--", label="Mean")
    axes[0].set(xlim=(start, end), ylabel="Vertical step (pixels)", title="Measured motion in 60 fps recording")
    axes[0].legend()
    sample = data[(data[:, 1] >= 8) & (data[:, 1] <= 10)]
    axes[1].plot(sample[:, 1], sample[:, 8], ".-", label="Note centroids")
    axes[1].plot(sample[:, 1], sample[:, 4], ".-", alpha=.6, label="Grid")
    axes[1].set(ylabel="Vertical step (pixels)", title="Two-second detail")
    axes[1].legend()
    axes[2].plot(sample[:, 1], sample[:, 7], ".-", color="tab:orange")
    axes[2].set(xlabel="Recording time (seconds)", ylabel="Scrollbar pixel change", title="Scrollbar updates over the same interval")
    fig.savefig(out / "motion.png", dpi=160)
    plt.close(fig)


if __name__ == "__main__":
    main()
