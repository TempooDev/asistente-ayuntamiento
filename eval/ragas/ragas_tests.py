"""Paired tests of the RAGAS metrics: hierarchical minus each flat variant, per question.

    python ragas_tests.py ../runs/<runId> [...]

Reads scores.csv (written by score.py) and writes ragas_tests.csv next to it, with the same columns and the same
tests as judge_free_tests.csv (paired bootstrap 95 % CI and sign-flip permutation p-value). All the judged
answers count, those without a reference answer included, like the means in summary.csv.
"""
from __future__ import annotations

import argparse
import sys
from pathlib import Path

import pandas as pd

import judge_free as jf

RAGAS = ["context_precision", "context_recall", "faithfulness", "answer_relevancy"]


def ragas_tests(scores: pd.DataFrame, seed: int = 42) -> pd.DataFrame:
    s = scores[~scores["failed"].astype(bool)].copy()
    s["answerable"] = True
    s["failed"] = False
    s["abstained"] = False
    old = jf.METRICS
    jf.METRICS = RAGAS
    try:
        return jf.paired_tests(s, seed=seed)
    finally:
        jf.METRICS = old


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run_dirs", type=Path, nargs="+")
    args = ap.parse_args(argv)
    for run_dir in args.run_dirs:
        tests = ragas_tests(pd.read_csv(run_dir / "scores.csv"))
        tests.to_csv(run_dir / "ragas_tests.csv", index=False)
        print(f"== {run_dir.name}")
        with pd.option_context("display.width", 200, "display.float_format", "{:.3f}".format):
            print(tests.to_string(index=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
