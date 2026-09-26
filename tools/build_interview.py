"""Render the editable English interview bank as a study workbook."""
from pathlib import Path
from html import escape
from reportlab.lib import colors
from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
from reportlab.lib.pagesizes import letter
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, PageBreak

root = Path(__file__).resolve().parents[1]
styles = getSampleStyleSheet()
styles.add(ParagraphStyle(name='CoverInterview',fontName='Helvetica-Bold',fontSize=32,leading=38,textColor=colors.HexColor('#142e46'),spaceAfter=20))
styles.add(ParagraphStyle(name='SectionInterview',fontName='Helvetica-Bold',fontSize=20,leading=25,spaceAfter=20,textColor=colors.HexColor('#142e46')))
styles.add(ParagraphStyle(name='QuestionInterview',fontName='Helvetica-Bold',fontSize=12,leading=17,spaceBefore=13,spaceAfter=7,keepWithNext=True,textColor=colors.HexColor('#116b6b')))
styles.add(ParagraphStyle(name='AnswerInterview',fontName='Helvetica',fontSize=10.5,leading=15.5,spaceAfter=11,textColor=colors.HexColor('#283949')))
text = (root/'docs/Interview-Questions.md').read_text(encoding='utf-8')
sections = [line[3:] for line in text.splitlines() if line.startswith('## ')]
def p(value, style='AnswerInterview'): return Paragraph(escape(value), styles[style])
story=[Spacer(1,75),p('HypermarketHub','CoverInterview'),p('Interview questions and answers','SectionInterview'),p('80 questions grounded in the actual .NET 10 backend, its tests and its documented limitations.'),Spacer(1,20),p('Use this workbook to practice explaining decisions, tracing requests and diagnosing failures. Read answers alongside the code; do not memorize claims you cannot demonstrate.'),p('26 September 2026 | English study edition'),PageBreak(),p('Preparation map','SectionInterview')]
for section in sections: story.append(p(section))
for block in text.split('\n\n')[1:]:
    block=block.strip()
    if not block: continue
    if block.startswith('## '): story.extend([PageBreak(),p(block[3:],'SectionInterview')])
    elif block.startswith('### '):
        lines=block.split('\n',1)
        story.append(p(lines[0][4:],'QuestionInterview'))
        if len(lines)>1:story.append(p(lines[1]))
    else: story.append(p(block.replace('\n',' ')))
def footer(canvas,doc):
    canvas.setFont('Helvetica',8);canvas.setFillColor(colors.HexColor('#607286'))
    canvas.drawString(48,29,'HypermarketHub | Interview workbook')
    canvas.drawRightString(564,29,str(doc.page))
SimpleDocTemplate(str(root/'docs/Interview-Questions.pdf'),pagesize=letter,leftMargin=48,rightMargin=48,topMargin=46,bottomMargin=48,title='HypermarketHub Interview Questions and Answers',author='HypermarketHub').build(story,onFirstPage=footer,onLaterPages=footer)
print('Generated docs/Interview-Questions.pdf')
