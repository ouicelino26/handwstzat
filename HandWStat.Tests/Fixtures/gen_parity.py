"""Generate scikit-learn reference values for the HandWStat recruitment engine.

Usage:
    python -E -P gen_parity.py <players_clean.csv> <out_dir>

Reads the master's-thesis dataset and projects it onto the 15 clustered field
features, in RecruitmentFeatureSet.FieldClustered declaration order.

All 201 rows are kept. pct_7m (PENALTY_RATE) is empty for the players who
never took a 7m, which is the same semantic the app encodes as null, so the
reference reproduces the app's documented rule rather than dropping those rows:

    per column, fit sklearn's StandardScaler on the NON-NULL values only;
    a null value scales to exactly 0.0 (the z-score of the cohort mean).

That makes the null rule a checked claim instead of an untested deviation.
The resulting matrix is then fed to sklearn for cosine distances, inertia and
silhouette, so every emitted number is sklearn's own.

Outputs:
    recruitment-parity-cohort.csv      player_id + 15 raw features (C# input)
    recruitment-parity-scaled.csv      sklearn-derived scaled matrix
    recruitment-parity-cosine.csv      sklearn cosine_distances, fixed pairs
    recruitment-parity-knn.csv         top-5 nearest by sklearn cosine distance
    recruitment-parity-reference.json  scaler params, partitions, provenance

No player names, teams or birth dates are emitted: the fixture carries only a
synthetic player_id and the numeric features.
"""

import csv
import hashlib
import json
import os
import sys

import numpy as np
import sklearn
from sklearn.metrics import silhouette_score
from sklearn.metrics import pairwise_distances_argmin_min
from sklearn.metrics.pairwise import cosine_distances
from sklearn.preprocessing import StandardScaler

# RecruitmentFeatureSet.FieldClustered, C1..C15, in declaration order.
# (code, source column in players_clean.csv, scale factor)
FEATURES = [
    ("GOALS_IN_PLAY",         "goals_in_play_60",            1.0),
    ("GOALS_7M",              "goals_7m_60",                 1.0),
    ("ASSISTS",               "assists_60",                  1.0),
    ("TURNOVERS",             "turnovers_60",                1.0),
    ("INTERCEPTIONS",         "interceptions_60",            1.0),
    ("SANCTIONS_CONCEDED",    "sanctions_conceded_60",       1.0),
    # The thesis stores percentages as 0-1 fractions; the app's rate features
    # are on the API's 0-100 scale, so these two are multiplied by 100.
    ("OPEN_PLAY_RATE",        "pct_dans_le_jeu",           100.0),
    ("PENALTY_RATE",          "pct_7m",                    100.0),
    ("ASSIST_TURNOVER_RATIO", "ratio_pd/pdb",                1.0),
    ("MISSED_SHOTS",          "missed_shots_60",             1.0),
    ("MISSED_7M",             "missed_7m_60",                1.0),
    ("BLOCKS",                "blocks_60",                   1.0),
    ("NEUTRALISATIONS",       "neutralisations_60",          1.0),
    ("FOULS_PROVOKED",        "offensive_fouls_provoked_60", 1.0),
    ("PENALTIES_CONCEDED",    "penalties_conceded_60",       1.0),
]


def parse_number(raw):
    """Parse a thesis-CSV cell. Returns None when the cell carries no value.

    ratio_pd/pdb is quoted and uses a French decimal comma ("-0,29").
    """
    if raw is None:
        return None
    s = raw.strip().strip('"')
    if s == "" or s.lower() in ("nan", "na", "none", "inf", "-inf"):
        return None
    s = s.replace(",", ".")
    try:
        v = float(s)
    except ValueError:
        return None
    return v if np.isfinite(v) else None


def write_csv(out_dir, name, header, body_rows):
    with open(os.path.join(out_dir, name), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh, lineterminator="\n")
        w.writerow(header)
        w.writerows(body_rows)


def main():
    if len(sys.argv) != 3:
        sys.exit("usage: gen_parity.py <players_clean.csv> <out_dir>")

    src, out_dir = sys.argv[1], sys.argv[2]
    os.makedirs(out_dir, exist_ok=True)

    with open(src, "rb") as fh:
        digest = hashlib.sha256(fh.read()).hexdigest()

    with open(src, newline="", encoding="utf-8-sig") as fh:
        rows = list(csv.DictReader(fh))

    missing = [col for _, col, _ in FEATURES if col not in rows[0]]
    if missing:
        sys.exit(f"source CSV is missing columns: {missing}")

    # Canonical order: sort by (joueuses, equipe) so player_id is reproducible
    # from the source file regardless of its physical row order.
    rows.sort(key=lambda r: (r["joueuses"], r["equipe"]))

    codes = [c for c, _, _ in FEATURES]
    n, k = len(rows), len(FEATURES)
    player_ids = np.arange(1, n + 1, dtype=int)

    # raw[i][j] is a float or None.
    raw = []
    for r in rows:
        row = []
        for _, col, mul in FEATURES:
            v = parse_number(r[col])
            row.append(None if v is None else v * mul)
        raw.append(row)

    # ---- per-column sklearn StandardScaler over non-null values -----------
    xs = np.zeros((n, k), dtype=np.float64)
    col_params = []

    for j in range(k):
        present = [i for i in range(n) if raw[i][j] is not None]
        values = np.asarray([raw[i][j] for i in present], dtype=np.float64)

        if len(present) < 2:
            # Degenerate by the app's rule: whole column scales to 0.
            col_params.append({
                "code": codes[j], "non_null": len(present),
                "degenerate": True, "mean": repr(0.0), "scale": repr(0.0),
            })
            continue

        scaler = StandardScaler()
        scaled = scaler.fit_transform(values.reshape(-1, 1)).ravel()
        scale = float(scaler.scale_[0])

        if scale == 0.0:
            col_params.append({
                "code": codes[j], "non_null": len(present),
                "degenerate": True, "mean": repr(float(scaler.mean_[0])),
                "scale": repr(0.0),
            })
            continue

        for pos, i in enumerate(present):
            xs[i, j] = scaled[pos]   # absent rows stay 0.0 by construction

        col_params.append({
            "code": codes[j], "non_null": len(present), "degenerate": False,
            "mean": repr(float(scaler.mean_[0])), "scale": repr(scale),
        })

    if any(p["degenerate"] for p in col_params):
        print("WARNING: degenerate columns present:",
              [p["code"] for p in col_params if p["degenerate"]])

    # ---- 1. the cohort the C# test will load ------------------------------
    write_csv(
        out_dir, "recruitment-parity-cohort.csv", ["player_id"] + codes,
        [[int(player_ids[i])] + ["" if v is None else repr(v) for v in raw[i]]
         for i in range(n)],
    )

    # ---- 2. the scaled matrix ---------------------------------------------
    write_csv(
        out_dir, "recruitment-parity-scaled.csv", ["player_id"] + codes,
        [[int(player_ids[i])] + [repr(float(v)) for v in xs[i]] for i in range(n)],
    )

    # ---- 3. cosine distances on fixed pairs -------------------------------
    dmat = cosine_distances(xs)
    pairs = [(i, (i * 7 + 3) % n) for i in range(n) if (i * 7 + 3) % n != i]
    write_csv(
        out_dir, "recruitment-parity-cosine.csv",
        ["player_id_a", "player_id_b", "cosine_distance"],
        [[int(player_ids[a]), int(player_ids[b]), repr(float(dmat[a, b]))]
         for a, b in pairs],
    )

    # ---- 4. top-5 nearest neighbours --------------------------------------
    # Values are sklearn's. The ordering rule is the app's documented one:
    # distance ascending, then player_id ascending.
    anchors = list(range(0, n, max(1, n // 20)))[:20]
    knn_rows = []
    for a in anchors:
        d = dmat[a]
        rank = 0
        for idx in np.lexsort((player_ids, d)):
            if idx == a:
                continue
            knn_rows.append([int(player_ids[a]), rank,
                             int(player_ids[idx]), repr(float(d[idx]))])
            rank += 1
            if rank == 5:
                break
    write_csv(
        out_dir, "recruitment-parity-knn.csv",
        ["anchor_player_id", "rank", "neighbor_player_id", "cosine_distance"],
        knn_rows,
    )

    # ---- 5. forced partitions: inertia + silhouette -----------------------
    partitions = {}
    for mod in (3, 4):
        labels = (player_ids % mod).astype(int)
        nk = int(labels.max()) + 1
        centroids = np.vstack([xs[labels == c].mean(axis=0) for c in range(nk)])

        # One assignment step onto those centroids. sklearn breaks ties by the
        # lowest centroid index, which is also the app's rule (strict < in the
        # inner loop), so the labels are comparable and not merely the inertia.
        nearest, dist = pairwise_distances_argmin_min(xs, centroids)

        partitions[f"player_id_mod_{mod}"] = {
            "modulus": mod,
            "k": nk,
            "cluster_sizes": [int((labels == c).sum()) for c in range(nk)],
            "centroids": [[repr(float(v)) for v in row] for row in centroids],
            "inertia": repr(float(((xs - centroids[labels]) ** 2).sum())),
            "mean_silhouette": repr(
                float(silhouette_score(xs, labels, metric="euclidean"))),
            "reassigned_labels": [int(v) for v in nearest],
            "reassigned_sizes": [int((nearest == c).sum()) for c in range(nk)],
            "reassigned_inertia": repr(float((dist ** 2).sum())),
        }

    reference = {
        "provenance": {
            "source_file": os.path.basename(src),
            "source_sha256": digest,
            "cohort_rows": n,
            "python": sys.version.split()[0],
            "numpy": np.__version__,
            "scikit_learn": sklearn.__version__,
        },
        "feature_codes": codes,
        "columns": col_params,
        "partitions": partitions,
    }

    with open(os.path.join(out_dir, "recruitment-parity-reference.json"),
              "w", encoding="utf-8") as fh:
        json.dump(reference, fh, indent=2)
        fh.write("\n")

    print(f"cohort rows   : {n}")
    print(f"features      : {k}")
    print(f"cosine pairs  : {len(pairs)}")
    print(f"knn anchors   : {len(anchors)}")
    print(f"sklearn       : {sklearn.__version__}  numpy {np.__version__}")
    for p in col_params:
        flag = "  DEGENERATE" if p["degenerate"] else ""
        print(f"  {p['code']:24s} non_null={p['non_null']:4d}{flag}")
    for name, p in partitions.items():
        print(f"{name}: k={p['k']} sizes={p['cluster_sizes']}")
        print(f"    inertia    = {p['inertia']}")
        print(f"    silhouette = {p['mean_silhouette']}")


if __name__ == "__main__":
    main()
