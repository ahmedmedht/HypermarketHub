from pathlib import Path
from PIL import Image,ImageOps,ImageDraw
from pypdf import PdfReader
root=Path(__file__).resolve().parents[1]
directory=root/'artifacts/pdf-review'
pages=sorted(directory.glob('page-*.png'))
for start in range(0,len(pages),4):
    sheet=Image.new('RGB',(1360,1840),'#cbd2da')
    for j,path in enumerate(pages[start:start+4]):
        img=Image.open(path).convert('RGB');img.thumbnail((650,870))
        x=20+(j%2)*680;y=35+(j//2)*920
        sheet.paste(img,(x,y))
        ImageDraw.Draw(sheet).text((x,y-20),path.stem,fill='black')
    sheet.save(directory/f'contact-{start//4+1}.png')
pdf=PdfReader(root/'docs/Study-Guide.pdf')
print({'pages':len(pdf.pages),'words':sum(len((p.extract_text() or '').split()) for p in pdf.pages)})
for i,p in enumerate(pdf.pages,1):
    text=p.extract_text() or ''
    print(i,len(text.split()),text.splitlines()[0])
