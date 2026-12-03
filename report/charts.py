"""Графіки та схема архітектури для звіту ЛР4 (matplotlib)."""
import os
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, FancyArrowPatch

plt.rcParams["font.family"] = "DejaVu Sans"
C_SEQ, C_PAR, C_A, C_B = "#4c72b0", "#dd8452", "#55a868", "#c44e52"


def _box(ax, x, y, w, h, text, fc="#eef3fb", ec="#3b5b92", fs=9):
    ax.add_patch(FancyBboxPatch((x, y), w, h, boxstyle="round,pad=0.02,rounding_size=0.08", fc=fc, ec=ec, lw=1.2))
    ax.text(x + w / 2, y + h / 2, text, ha="center", va="center", fontsize=fs, wrap=True)


def _arrow(ax, x1, y1, x2, y2, text=None, style="-|>", ls="-"):
    ax.add_patch(FancyArrowPatch((x1, y1), (x2, y2), arrowstyle=style, mutation_scale=12, lw=1.2, color="#333", linestyle=ls))
    if text:
        ax.text((x1 + x2) / 2, (y1 + y2) / 2 + 0.12, text, ha="center", fontsize=7.5, color="#333")


def architecture(path):
    fig, ax = plt.subplots(figsize=(11, 6.2))
    ax.set_xlim(0, 11); ax.set_ylim(0, 6.2); ax.axis("off")
    # гарячий шлях
    ax.text(0.1, 5.85, "Гарячий шлях (реальний час)", fontsize=10, weight="bold", color="#3b5b92")
    _box(ax, 0.1, 4.2, 1.6, 1.2, "Датчики КТ\n(емулятор гонки)", "#fdf3e1", "#b98a2e")
    _box(ax, 2.2, 4.2, 1.9, 1.2, "Ingest: N bounded-черг\nпартиція =\nhash(гонка, спортсмен)")
    _box(ax, 4.6, 4.2, 1.7, 1.2, "N обробників\n(дедуплікація,\nранжування)")
    _box(ax, 6.8, 4.2, 1.8, 1.2, "Кеш стану LiveRace\nвпорядковані списки\n+ immutable snapshot", "#e9f6ec", "#2f7d4a")
    _box(ax, 9.0, 4.2, 1.9, 1.2, "Вихідна черга →\nпублікатор\n(лідер, подіум, ривок)")
    for a, b in [(1.7, 2.2), (4.1, 4.6), (6.3, 6.8), (8.6, 9.0)]:
        _arrow(ax, a, 4.8, b, 4.8)
    _box(ax, 6.8, 2.65, 1.8, 0.9, "Читачі: режисер,\nжурналіст, тренер", "#fdf3e1", "#b98a2e")
    _arrow(ax, 7.7, 3.55, 7.7, 4.2, "читання без\nблокувань", style="<|-")
    # холодний шлях
    ax.text(0.1, 3.2, "Холодний шлях (історична аналітика)", fontsize=10, weight="bold", color="#3b5b92")
    _box(ax, 0.1, 1.6, 1.9, 1.1, "PostgreSQL\n(БД ЛР2/ЛР3)\nResults, Races, ...", "#f1ecf8", "#6a4c93")
    _box(ax, 2.6, 1.6, 2.1, 1.1, "Партиціоване сховище\nStore: партиція = гонка\n(КТ → масиви рядків)")
    _box(ax, 5.2, 1.6, 2.2, 1.1, "6 аналітичних запитів\nParallel.For за партиціями\n+ локальна агрегація")
    _arrow(ax, 2.0, 2.15, 2.6, 2.15, "завантаження")
    _arrow(ax, 4.7, 2.15, 5.2, 2.15)
    _arrow(ax, 8.2, 4.2, 6.2, 2.7, "історія гонок", ls="--")
    _box(ax, 8.9, 1.6, 2.0, 1.1, "Результати: таблиці,\nрейтинги, статистика\n(results.json)", "#e9f6ec", "#2f7d4a")
    _arrow(ax, 7.4, 2.15, 8.9, 2.15)
    # хмарні аналоги
    ax.text(0.1, 1.15, "Хмарні аналоги компонентів (Azure)", fontsize=10, weight="bold", color="#3b5b92")
    names = ["IoT Hub /\nEvent Hubs", "Партиції\nEvent Hubs", "Stream Analytics /\nAzure Functions", "Azure Cache\nfor Redis", "SignalR /\nPower BI", "Synapse serverless\nSQL pool + Data Lake"]
    for i, t in enumerate(names):
        _box(ax, 0.1 + i * 1.8, 0.05, 1.7, 0.95, t, "#f4f4f4", "#888", fs=8)
    fig.tight_layout()
    fig.savefig(path, dpi=170)
    plt.close(fig)


def queries_bar(path, b):
    qs = b["queries"]
    ids = [q["id"] for q in qs]
    seq = [q["seq"]["mean"] for q in qs]
    par = [q["par"]["mean"] for q in qs]
    x = range(len(ids)); w = 0.38
    fig, ax = plt.subplots(figsize=(8, 4.2))
    b1 = ax.bar([i - w / 2 for i in x], seq, w, label="Послідовно (1 потік)", color=C_SEQ)
    b2 = ax.bar([i + w / 2 for i in x], par, w, label="Паралельно (за партиціями)", color=C_PAR)
    for bars in (b1, b2):
        for r in bars:
            ax.text(r.get_x() + r.get_width() / 2, r.get_height(), f"{r.get_height():.2f}".replace(".", ","), ha="center", va="bottom", fontsize=7)
    ax.set_xticks(list(x)); ax.set_xticklabels(ids)
    ax.set_ylabel("Середній час, мс"); ax.set_title(f"Час виконання запитів ({b['rows']} записів)")
    ax.legend(); ax.grid(axis="y", alpha=.3)
    fig.tight_layout(); fig.savefig(path, dpi=170); plt.close(fig)


def scaling(path, bench):
    ks = [b["rows"] for b in bench]
    names = [m["name"].split(":")[0] for m in bench[0]["modes"]]
    fig, ax = plt.subplots(figsize=(8, 4.4))
    for i, col in enumerate([C_SEQ, C_PAR, C_A, C_B]):
        ys = [b["modes"][i]["time"]["mean"] for b in bench]
        ax.plot(ks, ys, marker="o", color=col, label=names[i])
    ax.set_xscale("log"); ax.set_yscale("log")
    ax.set_xlabel("Кількість записів у потоці/історії"); ax.set_ylabel("Середній час усіх 6 запитів, мс")
    ax.set_title("Залежність часу від обсягу даних"); ax.legend(fontsize=8); ax.grid(alpha=.3, which="both")
    fig.tight_layout(); fig.savefig(path, dpi=170); plt.close(fig)


def latency(path, run, req):
    stages = [("Черга", run["queueDelay"]), ("Обробка", run["processing"]), ("Подія → таблиця", run["total"]), ("Подія → публікація", run["endToEnd"]), ("Читання таблиці", run["read"])]
    fig, ax = plt.subplots(figsize=(8, 4.2))
    x = range(len(stages)); w = 0.26
    for j, (key, lab, col) in enumerate([("median", "медіана", C_SEQ), ("p99", "p99", C_PAR), ("max", "максимум", C_B)]):
        ax.bar([i + (j - 1) * w for i in x], [s[1][key] for s in stages], w, label=lab, color=col)
    ax.axhline(req, color="k", ls="--", lw=1); ax.text(len(stages) - 0.6, req * 1.15, f"вимога p99 ≤ {req:g} мс", ha="right", fontsize=8)
    ax.set_yscale("log"); ax.set_xticks(list(x)); ax.set_xticklabels([s[0] for s in stages], fontsize=8)
    ax.set_ylabel("Затримка, мс (лог. шкала)"); ax.set_title("Затримки конвеєра під час емуляції гонки")
    ax.legend(); ax.grid(axis="y", alpha=.3, which="both")
    fig.tight_layout(); fig.savefig(path, dpi=170); plt.close(fig)


def throughput(path, load, peak_real):
    res = load["results"]
    ws = [str(r["workers"]) for r in res]
    ys = [r["throughputMedian"] for r in res]
    fig, ax = plt.subplots(figsize=(8, 4.2))
    bars = ax.bar(ws, ys, color=C_SEQ)
    for r, y in zip(bars, ys):
        ax.text(r.get_x() + r.get_width() / 2, y, f"{y:,.0f}".replace(",", " "), ha="center", va="bottom", fontsize=8)
    ax.axhline(peak_real, color=C_B, ls="--", lw=1.2)
    ax.text(len(ws) - 0.5, peak_real * 1.3, f"піковий потік гонки ≈ {peak_real:.2f} под./с".replace(".", ","), ha="right", color=C_B, fontsize=8)
    ax.set_yscale("log"); ax.set_xlabel("Кількість обробників"); ax.set_ylabel("Пропускна здатність, подій/с (лог. шкала)")
    ax.set_title("Пропускна здатність конвеєра (burst)"); ax.grid(axis="y", alpha=.3, which="both")
    fig.tight_layout(); fig.savefig(path, dpi=170); plt.close(fig)
