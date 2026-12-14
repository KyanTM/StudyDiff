"""Create large original test documents outside the source tree."""
from pathlib import Path
from pptx import Presentation
from docx import Document
from reportlab.pdfgen.canvas import Canvas
p = Path("artifacts/bench-input")
p.mkdir(parents=True,exist_ok=True)
deck = Presentation()
for i in range(200):
    slide = deck.slides.add_slide(deck.slide_layouts[1])
    slide.shapes.title.text = f"Pipeline stage {i}"
    slide.placeholders[1].text = f"Stage {i} reads a signed artifact and records verification step {i*7}."
deck.save(p/"200.pptx")
pdf = Canvas(str(p/"500.pdf"))
for i in range(500):
    pdf.drawString(40,760,f"Observation record {i}")
    for j in range(18):
        pdf.drawString(40,720-j*24,f"Window {j} measured {i+j} observations during stage {i}.")
    pdf.showPage()
pdf.save()
word = Document()
for i in range(180):
    word.add_heading(f"Release stage {i}",1)
    for j in range(12):
        word.add_paragraph(f"Observation {j} records the baseline for stage {i}. Inspect the rolling average before proceeding.")
word.save(p/"handbook.docx")
