"""Допоміжні функції форматування Word-звіту (оформлення за зразком ЛР3: Times New Roman 14, інтервал 1,5)."""
import os
from docx import Document
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_COLOR_INDEX, WD_BREAK
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Pt, Cm, RGBColor

FONT = "Times New Roman"


def fmt(x, d=3):
    """Число з десятковою комою, як у ЛР3."""
    return f"{x:.{d}f}".replace(".", ",")


def fmt_int(x):
    return f"{int(round(x)):,}".replace(",", "\u00a0")


def _set_font(run, name=FONT, size=None, bold=None, italic=None):
    run.font.name = name
    rpr = run._element.get_or_add_rPr()
    rf = rpr.find(qn("w:rFonts"))
    if rf is None:
        rf = OxmlElement("w:rFonts"); rpr.append(rf)
    for a in ("w:ascii", "w:hAnsi", "w:eastAsia", "w:cs"):
        rf.set(qn(a), name)
    if size: run.font.size = Pt(size)
    if bold is not None: run.font.bold = bold
    if italic is not None: run.font.italic = italic


class Report:
    def __init__(self):
        self.doc = Document()
        self.fig_no = 0
        self.tab_no = 0
        sec = self.doc.sections[0]
        sec.page_width, sec.page_height = Cm(21), Cm(29.7)
        sec.left_margin, sec.right_margin = Cm(3), Cm(1.5)
        sec.top_margin, sec.bottom_margin = Cm(2), Cm(2)
        st = self.doc.styles["Normal"]
        st.font.name = FONT; st.font.size = Pt(14)
        st.element.rPr.rFonts.set(qn("w:eastAsia"), FONT)
        pf = st.paragraph_format
        pf.line_spacing = 1.5; pf.space_after = Pt(0); pf.space_before = Pt(0)
        for lvl in (1, 2, 3):
            h = self.doc.styles[f"Heading {lvl}"]
            h.font.name = FONT; h.font.size = Pt(14); h.font.bold = False; h.font.italic = False
            h.font.color.rgb = RGBColor(0, 0, 0)
            h.element.rPr.rFonts.set(qn("w:eastAsia"), FONT)
            h.element.rPr.rFonts.set(qn("w:ascii"), FONT); h.element.rPr.rFonts.set(qn("w:hAnsi"), FONT)
            h.paragraph_format.space_before = Pt(6); h.paragraph_format.space_after = Pt(6)
            h.paragraph_format.keep_with_next = True; h.paragraph_format.line_spacing = 1.5

    # ---------- текст ----------
    def p(self, text="", indent=True, align="j", bold=False, italic=False, size=None, spacing=None, keep=False, after=None):
        para = self.doc.add_paragraph()
        if text:
            self._runs(para, text, bold, italic, size)
        pf = para.paragraph_format
        pf.first_line_indent = Cm(1.25) if indent else Cm(0)
        para.alignment = {"j": WD_ALIGN_PARAGRAPH.JUSTIFY, "l": WD_ALIGN_PARAGRAPH.LEFT, "c": WD_ALIGN_PARAGRAPH.CENTER, "r": WD_ALIGN_PARAGRAPH.RIGHT}[align]
        if spacing: pf.line_spacing = spacing
        if keep: pf.keep_with_next = True
        if after is not None: pf.space_after = Pt(after)
        return para

    def _runs(self, para, text, bold=False, italic=False, size=None):
        # **жирний** у тексті
        parts = text.split("**")
        for i, part in enumerate(parts):
            if not part: continue
            r = para.add_run(part)
            _set_font(r, size=size, bold=(bold or i % 2 == 1), italic=italic)

    def h(self, text, level=1):
        para = self.doc.add_paragraph(style=f"Heading {level}")
        r = para.add_run(text); _set_font(r, size=14, bold=False)
        para.paragraph_format.first_line_indent = Cm(1.25)
        return para

    def item(self, text):
        """Позиція списку з тире, як у ЛР3."""
        para = self.p("", indent=False)
        para.paragraph_format.left_indent = Cm(1.25)
        para.paragraph_format.first_line_indent = Cm(-0.6)
        self._runs(para, "– " + text)
        return para

    def pagebreak(self):
        self.doc.add_paragraph().add_run().add_break(WD_BREAK.PAGE)

    def placeholder(self, text):
        para = self.p("", indent=False, align="c")
        r = para.add_run(f"[{text}]"); _set_font(r, size=12, italic=True)
        r.font.highlight_color = WD_COLOR_INDEX.YELLOW
        return para

    # ---------- код ----------
    def code(self, text, size=8.5):
        para = self.doc.add_paragraph()
        pf = para.paragraph_format
        pf.first_line_indent = Cm(0); pf.line_spacing = 1.0; pf.space_after = Pt(6)
        para.alignment = WD_ALIGN_PARAGRAPH.LEFT
        r = para.add_run(text.rstrip("\n").replace("\t", "    "))
        _set_font(r, name="Courier New", size=size)
        return para

    # ---------- рисунки ----------
    def figure(self, path, caption, width_cm=15.0):
        self.fig_no += 1
        para = self.p("", indent=False, align="c", keep=True)
        para.add_run().add_picture(path, width=Cm(width_cm))
        self.p(f"Рисунок {self.fig_no} – {caption}", indent=False, align="c", after=8)

    @staticmethod
    def _read_console(path, head=15, tail=40):
        raw = open(path, "rb").read()
        text = raw.decode("utf-16") if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else raw.decode("utf-8-sig", errors="replace")
        lines = text.replace("\r", "").split("\n")
        if len(lines) > head + tail + 5:
            lines = lines[:head] + ["..."] + lines[-tail:]
        return "\n".join(lines)

    def screenshot(self, files, caption, hint, width_cm=15.5, txt=None):
        """Вставляє знімки екрана, якщо вони є у папці screens/, інакше – жовтий плейсхолдер із командою."""
        self.fig_no += 1
        files = [f for f in files if os.path.exists(f)]
        if files:
            for f in files:
                para = self.p("", indent=False, align="c", keep=True)
                para.add_run().add_picture(f, width=Cm(width_cm))
        elif txt and [t for t in txt if os.path.exists(t)]:
            for t in [t for t in txt if os.path.exists(t)]:
                self.code(self._read_console(t), size=7.5)
        else:
            self.placeholder(f"ВСТАВИТИ СКРИНШОТ: {hint}")
        self.p(f"Рисунок {self.fig_no} – {caption}", indent=False, align="c", after=8)

    # ---------- таблиці ----------
    def caption(self, text):
        self.tab_no += 1
        self.p(f"Таблиця 4.{self.tab_no} – {text}", indent=False, align="l", keep=True)

    def table(self, headers, rows, widths_cm, size=11, align=None, header_fill="D9D9D9", bold_first_col=False):
        t = self.doc.add_table(rows=1, cols=len(headers))
        t.style = "Table Grid"; t.alignment = WD_TABLE_ALIGNMENT.CENTER; t.autofit = False
        for i, wd in enumerate(widths_cm): t.columns[i].width = Cm(wd)
        self._fill_row(t.rows[0], headers, widths_cm, size, header=True, fill=header_fill)
        self._repeat_header(t.rows[0])
        for ri, row in enumerate(rows):
            cells = t.add_row()
            self._fill_row(cells, row, widths_cm, size, align=align, bold_first=bold_first_col)
            self._no_split(cells)
        self.p("", indent=False, spacing=0.6)
        return t

    def _fill_row(self, row, vals, widths, size, header=False, fill=None, align=None, bold_first=False):
        for i, (cell, v) in enumerate(zip(row.cells, vals)):
            cell.width = Cm(widths[i])
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
            para = cell.paragraphs[0]
            pf = para.paragraph_format
            pf.first_line_indent = Cm(0); pf.line_spacing = 1.0; pf.space_after = Pt(1); pf.space_before = Pt(1)
            a = "c" if header else (align[i] if align else ("l" if i == 0 else "c"))
            para.alignment = {"l": WD_ALIGN_PARAGRAPH.LEFT, "c": WD_ALIGN_PARAGRAPH.CENTER, "r": WD_ALIGN_PARAGRAPH.RIGHT}[a]
            r = para.add_run(str(v))
            _set_font(r, size=size, bold=header or (bold_first and i == 0))
            if fill:
                tcPr = cell._element.get_or_add_tcPr()
                shd = OxmlElement("w:shd"); shd.set(qn("w:val"), "clear"); shd.set(qn("w:color"), "auto"); shd.set(qn("w:fill"), fill)
                tcPr.append(shd)

    @staticmethod
    def _repeat_header(row):
        trPr = row._tr.get_or_add_trPr()
        el = OxmlElement("w:tblHeader"); el.set(qn("w:val"), "true"); trPr.append(el)

    @staticmethod
    def _no_split(row):
        trPr = row._tr.get_or_add_trPr()
        el = OxmlElement("w:cantSplit"); el.set(qn("w:val"), "true"); trPr.append(el)

    def merge_vertical(self, table, col, r0, r1):
        """Об'єднати клітинки стовпця col у рядках r0..r1 (індекси з урахуванням заголовка)."""
        a = table.cell(r0, col); b = table.cell(r1, col)
        m = a.merge(b)
        # залишити лише перший абзац
        for extra in m.paragraphs[1:]:
            extra._element.getparent().remove(extra._element)
        return m

    def save(self, path):
        self.doc.save(path)
