"""Genera las tablas por pregunta del apéndice A de la memoria a partir de las ejecuciones E3 y E4.

    python appendix_tables.py [--out ../../memoria/apendices/tablas]

Lee scores.csv (RAGAS, juez local) y judge_free.csv de cada ejecución y escribe cuatro ficheros LaTeX con el cuerpo de
una tabla ``longtable`` cada uno (filas, sin cabecera), que el apéndice incluye con \\input:

    ap-e3.tex, ap-e4.tex             fidelidad (F), recall de contexto (CR) y hit@1 (H) por pregunta
    ap-e3-detalle.tex, ap-e4-detalle.tex   precisión (CP), hit@5 (H5), relevancia (R) y abstención (A)
"""
from __future__ import annotations

import argparse
import sys
from pathlib import Path

import pandas as pd

RUNS = Path(__file__).resolve().parent.parent / "runs"
SETS = {"e3": "20261211-233023", "e4": "20261211-233400"}
PIPELINES = ["Baseline", "Recursive", "Semantic", "Hierarchical"]
CATEGORIES = {
    "empleo-publico": "empleo",
    "ayudas": "ayudas",
    "normativa": "normativa",
    "tributos": "tributos",
    "pequeno": "pequeño",
    "mediano": "mediano",
    "grande": "grande",
    "distractor": "distractores",
    "mixto": "mixta",
    "sin-respuesta": "sin resp.",
}


def num(value: float | None, decimals: int = 2) -> str:
    if value is None or pd.isna(value):
        return "---"
    return f"{value:.{decimals}f}".replace(".", ",")


def binary(value: float | None) -> str:
    if value is None or pd.isna(value):
        return "---"
    return str(int(round(value)))


def load(run_id: str) -> pd.DataFrame:
    scores = pd.read_csv(RUNS / run_id / "scores.csv")
    free = pd.read_csv(RUNS / run_id / "judge_free.csv")[["question_id", "pipeline", "answerable", "abstained"]]
    return scores.merge(free, on=["question_id", "pipeline"], how="left")


ORDER = {"s": 0, "m": 1, "l": 2, "d": 3, "x": 4, "n": 5}


def question_order(df: pd.DataFrame) -> list[str]:
    """Orden del conjunto: las preguntas q01.. tal cual; las de la batería por tamaño (s, m, l, d, x, n)."""
    return sorted(df["question_id"].unique(), key=lambda q: (ORDER.get(q[0], -1), q))


def rows(df: pd.DataFrame, columns) -> list[str]:
    out = []
    for qid in question_order(df):
        q = df[df["question_id"] == qid]
        category = CATEGORIES[q["category"].iloc[0]]
        cells = [qid, category]
        for pipeline in PIPELINES:
            r = q[q["pipeline"] == pipeline]
            cells += columns(r.iloc[0] if len(r) else None)
        out.append(" & ".join(cells) + " \\\\")
    return out


def quality_columns(r) -> list[str]:
    if r is None:
        return ["---"] * 3
    return [num(r["faithfulness"]), num(r["context_recall"]), binary(r["hit@1"]) if r["answerable"] else "---"]


def detail_columns(r) -> list[str]:
    if r is None:
        return ["---"] * 4
    answerable = bool(r["answerable"])
    return [
        num(r["context_precision"]),
        binary(r["hit@5"]) if answerable else "---",
        num(r["answer_relevancy"]),
        ("sí" if r["abstained"] else "") if answerable else "---",
    ]


def detail_rows(df: pd.DataFrame) -> list[str]:
    out = []
    for qid in question_order(df):
        q = df[df["question_id"] == qid]
        cells = [qid]
        for pipeline in PIPELINES:
            r = q[q["pipeline"] == pipeline]
            cells += detail_columns(r.iloc[0] if len(r) else None)
        out.append(" & ".join(cells) + " \\\\")
    return out


SIGNIFICANCE = [
    ("e3", "E3, conjunto principal", "20261211-233023"),
    ("e4", "E4, batería variada", "20261211-233400"),
    ("e5", "E5, conjunto generado", "20261211-233932"),
]
FREE_METRICS = [
    ("doc_hit@1", "hit@1"),
    ("doc_hit@5", "hit@5"),
    ("false_abstention", "Abstención indebida"),
    ("facts_in_reference_units", "Dato en el contexto"),
    ("passage_in_generation", "Pasaje en el contexto"),
]
JUDGE_METRICS = [
    ("context_recall", "Recall de contexto"),
    ("faithfulness", "Fidelidad"),
    ("answer_relevancy", "Relevancia"),
]
AGAINST = {"Baseline": "Tamaño fijo", "Recursive": "Recursiva", "Semantic": "Semántica"}


def p_value(p: float) -> str:
    return r"$<0{,}001$" if p < 0.001 else f"{p:.3f}".replace(".", ",")


def signed(value: float) -> str:
    text = f"{abs(value):.2f}".replace(".", "{,}")
    if text == "0{,}00":
        return "$0{,}00$"
    return f"$+{text}$" if value > 0 else f"$-{text}$"


def interval(low: float, high: float) -> str:
    def part(v: float) -> str:
        text = f"{abs(v):.2f}".replace(".", ",")
        if text == "0,00":
            return text
        return f"$-{text.replace(',', '{,}')}$" if v < 0 else text

    return f"[{part(low)};" + r"\ " + f"{part(high)}]"


def significance_rows() -> list[str]:
    """Jerárquica menos cada plana: métricas sin juez (primera pasada) y métricas de RAGAS con Claude Sonnet 5.5."""
    blocks = []
    for _key, title, run_id in SIGNIFICANCE:
        free = pd.read_csv(RUNS / run_id / "judge_free_tests.csv")
        judged = pd.read_csv(RUNS / f"{run_id}-sonnet" / "ragas_tests.csv")
        # Fila normal y no \multicolumn: justo detrás de \endhead, un \multicolumn da error.
        lines = [rf"{{\emph{{{title}}}}} & & & & & \\"]
        for source, metrics in ((free, FREE_METRICS), (judged, JUDGE_METRICS)):
            for metric, label in metrics:
                part = source[source["metric"] == metric]
                for i, pipeline in enumerate(AGAINST):
                    r = part[part["against"] == pipeline]
                    if r.empty:
                        continue
                    r = r.iloc[0]
                    first = label if i == 0 else ""
                    lines.append(
                        f"{first} & {AGAINST[pipeline]} & {signed(r.mean_diff)} & {interval(r.ci_low, r.ci_high)} "
                        f"& {p_value(r.p_permutation)} & {int(r.n)} \\\\"
                    )
        blocks.append("\n".join(lines))
    return [("\n" + r"\midrule" + "\n").join(blocks)]


QUALITY_HEAD = r"""& & \multicolumn{3}{c}{Tamaño fijo} & \multicolumn{3}{c}{Recursiva} & \multicolumn{3}{c}{Semántica} & \multicolumn{3}{c}{Jerárquica} \\
\cmidrule(lr){3-5}\cmidrule(lr){6-8}\cmidrule(lr){9-11}\cmidrule(lr){12-14}
\textbf{Id.} & \textbf{Categoría} & F & CR & H & F & CR & H & F & CR & H & F & CR & H \\"""
DETAIL_HEAD = r"""& \multicolumn{4}{c}{Tamaño fijo} & \multicolumn{4}{c}{Recursiva} & \multicolumn{4}{c}{Semántica} & \multicolumn{4}{c}{Jerárquica} \\
\cmidrule(lr){2-5}\cmidrule(lr){6-9}\cmidrule(lr){10-13}\cmidrule(lr){14-17}
\textbf{Id.} & CP & H5 & R & A & CP & H5 & R & A & CP & H5 & R & A & CP & H5 & R & A \\"""
SIGNIFICANCE_HEAD = (
    r"\textbf{Métrica} & \textbf{Jerárquica frente a} & \textbf{Diferencia} & \textbf{IC 95\,\%} & \textbf{$p$} & \textbf{$n$} \\"
)


def environment(colspec: str, head: str, body: list[str], caption: str, label: str, size: str = "footnotesize",
                tabcolsep: str = "3pt", stretch: str = "") -> str:
    """Una tabla ``longtable`` completa, para incluirla con \\input fuera de cualquier otro entorno."""
    return "\n".join(
        [
            rf"\begin{{{size}}}",
            rf"\setlength{{\tabcolsep}}{{{tabcolsep}}}{stretch}",
            rf"\begin{{longtable}}{{{colspec}}}",
            rf"\caption{caption}\label{{{label}}}\\",
            r"\toprule",
            head,
            r"\midrule",
            r"\endfirsthead",
            r"\toprule",
            head,
            r"\midrule",
            r"\endhead",
            *body,
            r"\bottomrule",
            r"\end{longtable}",
            rf"\end{{{size}}}",
            "",
        ]
    )


QUALITY_SPEC = r"@{}l l rrr rrr rrr rrr@{}"
DETAIL_SPEC = r"@{}l rrrc rrrc rrrc rrrc@{}"
CAPTIONS = {
    "e3": (r"{Fidelidad (F), recall de contexto (CR) y hit@1 (H) por pregunta en la colección completa (E3)}", "tab:ap-e3"),
    "e4": (r"{Fidelidad (F), recall de contexto (CR) y hit@1 (H) por pregunta en la batería variada (E4)}", "tab:ap-e4"),
    "e3-detalle": (
        r"[Precisión, hit@5, relevancia y abstención por pregunta (E3)]{Precisión de contexto (CP), hit@5 (H5), relevancia (R) "
        r"y abstención (A) por pregunta en la colección completa (E3)}",
        "tab:ap-e3-detalle",
    ),
    "e4-detalle": (
        r"[Precisión, hit@5, relevancia y abstención por pregunta (E4)]{Precisión de contexto (CP), hit@5 (H5), relevancia (R) "
        r"y abstención (A) por pregunta en la batería variada (E4)}",
        "tab:ap-e4-detalle",
    ),
}
SIGNIFICANCE_CAPTION = (
    r"[Diferencias entre la jerárquica y cada variante plana]{Diferencia media por pregunta entre la jerárquica y cada variante "
    r"plana, con su intervalo de confianza al 95\,\% (\emph{bootstrap} pareado), el valor $p$ de la prueba de permutación pareada "
    r"exacta (todas las asignaciones de signo de las diferencias no nulas) y el número de preguntas $n$. Las métricas sin juez, "
    r"sobre las preguntas con respuesta (el dato, solo sobre las que tienen datos comprobables); las de RAGAS, sobre todas las "
    r"respuestas puntuadas con Claude Sonnet 5.5.}"
)


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=RUNS.parent.parent / "memoria" / "apendices" / "tablas")
    args = ap.parse_args(argv)
    args.out.mkdir(parents=True, exist_ok=True)

    def write(name: str, text: str) -> None:
        # newline="\n": los .tex del repositorio no se mezclan con CRLF
        (args.out / f"ap-{name}.tex").write_text(text, encoding="utf-8", newline="\n")

    for name, run_id in SETS.items():
        df = load(run_id)
        caption, label = CAPTIONS[name]
        write(name, environment(QUALITY_SPEC, QUALITY_HEAD, rows(df, quality_columns), caption, label))
        caption, label = CAPTIONS[f"{name}-detalle"]
        write(f"{name}-detalle", environment(DETAIL_SPEC, DETAIL_HEAD, detail_rows(df), caption, label,
                                              size="scriptsize", tabcolsep="2.2pt", stretch=r"\renewcommand{\arraystretch}{0.92}"))
        print(f"{name}: {df['question_id'].nunique()} preguntas")
    write("significacion", environment(r"@{}l l r c r r@{}", SIGNIFICANCE_HEAD, significance_rows(), SIGNIFICANCE_CAPTION,
                                       "tab:significacion", tabcolsep="4pt"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
