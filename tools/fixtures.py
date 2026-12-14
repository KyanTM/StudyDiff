"""Regenerate original StudyDiff fixtures with python-pptx, python-docx and reportlab."""
from pathlib import Path
from pptx import Presentation
from pptx.util import Inches, Pt
from pptx.dml.color import RGBColor
from docx import Document
from reportlab.pdfgen.canvas import Canvas
from PIL import Image, ImageDraw
from io import BytesIO

out = Path(__file__).resolve().parents[1] / "samples" / "DemoWorkspace"
out.mkdir(parents=True, exist_ok=True)
original = [
    ("Delivery pipelines", "A pipeline records the checks between a commit and a release."),
    ("Branch strategy", "Develop → Test → Main", "The integration branch receives changes after code review."),
    ("Continuous delivery", "A passing build automatically deploys to production."),
    ("Build artifacts", "Promote the same signed artifact through every environment."),
    ("Manual handoff", "Send the release checklist to the operations mailbox."),
    ("Release budget", "Each stage has a maximum wait time."),
    ("Verification", "Record the result of the environment check."),
    ("Verification", "Record the result of the environment check."),
    ("Rollback", "Retain the previous artifact until the observation window closes.")
]
revised = [original[0], ("Branch strategy","Develop → Release branch → Main",original[1][2]),
           original[3], ("Continuous delivery","A passing build is ready for production. Deployment requires approval."),
           original[5], ("Canary release","Route 5% of traffic to the new build before increasing exposure."),
           original[6], original[7], original[8]]
for v, rows in enumerate([original,revised], 1):
    p = Presentation()
    for title,*body in rows:
        s = p.slides.add_slide(p.slide_layouts[1])
        s.shapes.title.text = title
        box = s.placeholders[1].text_frame
        for n, line in enumerate(body):
            para = box.paragraphs[0] if n == 0 else box.add_paragraph()
            para.text = line
            para.runs[0].font.size = Pt(24)
            if title == "Rollback" and v == 2:
                para.runs[0].font.color.rgb = RGBColor.from_string("7145C6")
        if title == "Release budget":
            table = s.shapes.add_table(2,2, Inches(1), Inches(4), Inches(7), Inches(1)).table
            for cell, value in zip(table.iter_cells(), ["Stage","Minutes","Acceptance","15" if v==1 else "10"]):
                cell.text=value
        if title == "Build artifacts":
            s.notes_slide.notes_text_frame.text = "Compare the digest before promotion."
    p.save(out / f"Delivery pipelines v{v}.pptx")
doc = Document()
doc.add_heading("Release preparation",1)
doc.add_paragraph("Retain a signed copy of each artifact.")
doc.add_paragraph("Check the artifact digest.",style="List Bullet")
doc.add_heading("Observation window",2)
table = doc.add_table(rows=1,cols=2)
table.cell(0,0).text="Threshold"; table.cell(0,1).text="5% ± 1%"
doc.save(out/"Release handbook.docx")
pdf = Canvas(str(out/"Observation sheet.pdf"))
pdf.drawString(64,760,"Observation window")
pdf.drawString(64,720,"Compare the error rate before and after deployment.")
pdf.showPage()
im = Image.new("RGB",(220,100),"white")
ImageDraw.Draw(im).text((10,20),"Visual observation record",fill="black")
pdf.drawInlineImage(im,64,600)
pdf.showPage()
pdf.save()
