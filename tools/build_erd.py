"""Generate the data dictionary and vector ERD from immutable SQL migrations.

The parser intentionally supports this repository's explicit DDL subset and fails
if a new ALTER statement is not recognized. SQL integration tests compare its
snapshot to actual sys.columns/foreign_keys/indexes on freshly migrated databases.
"""
from pathlib import Path
import re
import json
from reportlab.lib import colors
from reportlab.graphics.shapes import Drawing, Rect, String, Line, Polygon
from reportlab.graphics import renderSVG, renderPDF
from reportlab.pdfgen import canvas

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'docs'
SERVICES=['Identity','Inventory','Sales']
WIDTH,HEIGHT=1190,842
INK=colors.HexColor('#17354e'); TEAL=colors.HexColor('#177c7a'); GRAY=colors.HexColor('#647588')

def parse_schema():
    schema={}
    for service in SERVICES:
        tables={}
        for path in sorted((ROOT/'sql').glob(service+'.*.sql')):
            sql=path.read_text(encoding='utf-8-sig')
            for name,body in re.findall(r'CREATE TABLE \[(\w+)\] \((.*?)\n\);',sql,re.S):
                columns=[]
                for column,type_name,args,nullability in re.findall(r'^\s*\[(\w+)\] (\w+)(\([^)]*\))? (NOT NULL|NULL)',body,re.M):
                    columns.append({'name':column,'type':type_name+(args or ''),'nullable':nullability=='NULL'})
                pk=re.search(r'PRIMARY KEY \(([^)]+)\)',body)
                fks=[]
                for fk,column,parent,parent_column,delete in re.findall(r'CONSTRAINT \[(\w+)\] FOREIGN KEY \(\[(\w+)\]\) REFERENCES \[(\w+)\] \(\[(\w+)\]\) ON DELETE ([A-Z ]+)',body):
                    fks.append({'name':fk,'column':column,'parentTable':parent,'parentColumn':parent_column,'onDelete':delete.strip()})
                tables[name]={'columns':columns,'primaryKey':re.findall(r'\[(\w+)\]',pk.group(1)) if pk else [],'foreignKeys':fks,'uniqueIndexes':[]}
            for index,table,column_list in re.findall(r'CREATE UNIQUE INDEX \[(\w+)\] ON \[(\w+)\] \(([^)]+)\)',sql):
                tables[table]['uniqueIndexes'].append({'name':index,'columns':re.findall(r'\[(\w+)\]',column_list)})
            for alter in re.findall(r'^ALTER TABLE .*?;',sql,re.M):
                match=re.fullmatch(r'ALTER TABLE (\w+) ADD (\w+) (\w+) NOT NULL CONSTRAINT (\w+) DEFAULT (\d+);',alter)
                if not match:raise ValueError('Unsupported migration DDL: '+path.name)
                table,column,type_name,_,default=match.groups()
                tables[table]['columns'].append({'name':column,'type':type_name,'nullable':False,'default':default})
        schema[service]=tables
    return schema

def base(title,subtitle):
    d=Drawing(WIDTH,HEIGHT)
    d.add(Rect(0,0,WIDTH,HEIGHT,fillColor=colors.white,strokeColor=None))
    d.add(String(50,HEIGHT-58,title,fontName='Helvetica-Bold',fontSize=26,fillColor=INK))
    d.add(String(50,HEIGHT-84,subtitle,fontName='Helvetica',fontSize=12,fillColor=GRAY))
    return d

def label(d,x,y,text,size=11,color=INK,bold=False):
    d.add(String(x,y,text,fontName='Helvetica-Bold' if bold else 'Helvetica',fontSize=size,fillColor=color))

def box(d,x,top,name,table,width=480):
    footer=20+len(table['uniqueIndexes'])*18
    height=49+len(table['columns'])*22+footer
    bottom=top-height
    d.add(Rect(x,bottom,width,height,rx=7,fillColor=colors.HexColor('#f4f8fb'),strokeColor=colors.HexColor('#90aabd')))
    d.add(Rect(x,top-36,width,36,fillColor=INK,strokeColor=None))
    label(d,x+14,top-25,name,15,colors.white,True)
    unique_single={idx['columns'][0] for idx in table['uniqueIndexes'] if len(idx['columns'])==1}
    fks={fk['column'] for fk in table['foreignKeys']}
    for index,column in enumerate(table['columns']):
        y=top-58-index*22
        flags=[]
        if column['name'] in table['primaryKey']:flags.append('PK')
        if column['name'] in fks:flags.append('FK')
        if column['name'] in unique_single:flags.append('UK')
        label(d,x+14,y,column['name'],12,INK,bool(flags))
        label(d,x+225,y,column['type']+(' NULL' if column['nullable'] else ' NOT NULL'),11,GRAY)
        label(d,x+420,y,','.join(flags),10,TEAL,True)
    for index,unique in enumerate(table['uniqueIndexes']):
        label(d,x+14,bottom+14+(len(table['uniqueIndexes'])-1-index)*18,'UNIQUE: '+', '.join(unique['columns']),10,TEAL)
    return (x,bottom,x+width,top)

def connector(d,points,text,tx,ty,dashed=False):
    for a,b in zip(points,points[1:]):
        d.add(Line(*a,*b,strokeColor=TEAL,strokeWidth=1.6,strokeDashArray=[5,4] if dashed else None))
    end=points[-1];before=points[-2]
    if end[0]!=before[0]:
        direction=1 if end[0]>before[0] else -1
        pts=[end[0],end[1],end[0]-direction*9,end[1]+4,end[0]-direction*9,end[1]-4]
    else:
        direction=1 if end[1]>before[1] else -1
        pts=[end[0],end[1],end[0]-4,end[1]-direction*9,end[0]+4,end[1]-direction*9]
    d.add(Polygon(pts,fillColor=TEAL,strokeColor=None))
    label(d,tx,ty,text,10,TEAL)

def physical(service,tables):
    d=base('HypermarketHub | '+service+' physical ERD','Authoritative source: sql/'+service+'.*.sql | SQL integration tests verify this snapshot against the database.')
    layouts={
        'Identity':{'Accounts':(50,715),'RefreshSessions':(650,715),'SecurityEvents':(650,390)},
        'Inventory':{'Products':(50,715),'StockMovements':(650,715),'Reservations':(50,360),'ReservationLine':(650,360)},
        'Sales':{'Orders':(50,715),'OrderLine':(650,715),'OrderEvent':(650,370)}
    }
    positions={name:box(d,*layouts[service][name],name,table) for name,table in tables.items()}
    for name,table in tables.items():
        child=positions[name]
        for fk in table['foreignKeys']:
            parent=positions[fk['parentTable']]
            if service=='Inventory' and name=='ReservationLine' and fk['parentTable']=='Products':
                connector(d,[(parent[2],parent[3]-98),(580,parent[3]-98),(580,400),(1160,400),(1160,child[3]-98),(child[2],child[3]-98)],'Products 1 : 0..N',780,411)
                continue
            sy=parent[3]-75;ey=child[3]-75
            lane=580 if fk['parentTable']!='Reservations' else 610
            connector(d,[(parent[2],sy),(lane,sy),(lane,ey),(child[0],ey)],'1 : 0..N',lane+4,ey+8)
    notes={
        'Identity':['RefreshSessions.AccountId -> Accounts.Id: NO ACTION on delete.',
                    'SecurityEvents.AccountId is a logical local reference, deliberately without a SQL foreign key.',
                    'Role CHECK: Owner, Staff or Customer. TokenHash is nvarchar(64), not char(64).'],
        'Inventory':['Product FKs use NO ACTION; reservation-line ownership uses CASCADE on reservation delete.',
                     'Reservations.Id is the Sales order ID, but has no cross-database FK.',
                     'StockMovements.ActorId is a logical account ID; Guid.Empty denotes automated reservation/compensation.',
                     'Stock CHECK: 0..10,000,000; Price CHECK: > 0. Finalized defaults to 0 (Inventory.002).'],
        'Sales':['OrderLine and OrderEvent have CASCADE delete to Orders. CustomerId/ProductId are logical cross-service IDs.',
                 'Orders require 1..50 lines in the application; SQL FK cardinality itself is 0..N.',
                 'ProductName and UnitPrice are historical snapshots. Orders.CreatedAt is retained with retry timestamps.']
    }
    for i,note in enumerate(notes[service]):label(d,50,100-i*18,note,11,GRAY)
    label(d,50,22,'PK primary key | FK SQL foreign key | UK single-column unique index | solid arrow: parent to child',10)
    return d

def overview(schema):
    d=base('HypermarketHub | Data ownership and logical references','Three databases on one development SQL Server instance. Separate ownership also applies when hosted independently.')
    for i,service in enumerate(SERVICES):
        x=50+i*380;top=625
        d.add(Rect(x,300,330,325,rx=10,fillColor=colors.HexColor('#f1f6fa'),strokeColor=colors.HexColor('#90aabd')))
        label(d,x+18,top-37,service+' database',18,INK,True)
        for j,name in enumerate(schema[service]):label(d,x+18,top-78-j*38,name,14)
    connector(d,[(215,625),(215,686),(975,686),(975,625)],'Accounts.Id -> Orders.CustomerId (logical; no FK)',400,699,True)
    connector(d,[(215,300),(215,250),(595,250),(595,300)],'Accounts.Id -> StockMovements.ActorId (logical)',240,230,True)
    connector(d,[(595,300),(595,183),(975,183),(975,300)],'Products.Id -> OrderLine.ProductId (logical)',625,163,True)
    label(d,50,113,'Reservations.Id = Orders.Id is an idempotency/workflow correlation, not a SQL relationship.',12,TEAL,True)
    label(d,50,82,'Solid physical foreign keys appear on the following pages. Dashed connectors here are application-level references.',11,GRAY)
    label(d,50,61,'Each database also has a SchemaVersions deployment ledger: Name nvarchar(160) PK, Hash char(64), AppliedAt datetimeoffset.',11,GRAY)
    label(d,50,40,'SchemaVersions is created by tools/Database; it is not a business entity or a cross-service join.',11,GRAY)
    return d

def build():
    schema=parse_schema();OUT.mkdir(exist_ok=True)
    (OUT/'schema.json').write_text(json.dumps(schema,indent=2)+'\n',encoding='utf-8')
    drawings=[overview(schema)]+[physical(s,schema[s]) for s in SERVICES]
    pdf=canvas.Canvas(str(OUT/'ERD.pdf'),pagesize=(WIDTH,HEIGHT));pdf.setTitle('HypermarketHub SQL Server Entity Relationship Diagrams')
    for i,drawing in enumerate(drawings):
        renderPDF.draw(drawing,pdf,0,0);pdf.showPage()
        renderSVG.drawToFile(drawing,str(OUT/('ERD.svg' if i==0 else 'ERD-'+SERVICES[i-1]+'.svg')))
    pdf.save()
    md='# SQL Server data dictionary\n\nGenerated from committed migrations by tools/build_erd.py. SchemaContractTests compares the snapshot to live SQL metadata.\n\n'
    for service,tables in schema.items():
        md+='## '+service+'\n\n```mermaid\nerDiagram\n'
        for name,table in tables.items():
            for fk in table['foreignKeys']:md+=f'  {fk["parentTable"]} ||--o{{ {name} : "{fk["column"]}"\n'
        md+='```\n\n'
        for name,table in tables.items():
            md+='### '+name+'\n\n| Column | SQL type | Nullable | Key |\n|---|---|---|---|\n'
            for col in table['columns']:
                keys=[]
                if col['name'] in table['primaryKey']:keys.append('PK')
                if any(fk['column']==col['name'] for fk in table['foreignKeys']):keys.append('FK')
                md+=f'| {col["name"]} | {col["type"]} | {col["nullable"]} | {", ".join(keys)} |\n'
            for unique in table['uniqueIndexes']:md+='\nUnique index: '+', '.join(unique['columns'])+'.\n'
            md+='\n'
    md+='## Logical references and deployment ledger\n\nAccounts to Orders.CustomerId, Accounts to StockMovements.ActorId, Products to OrderLine.ProductId, and Orders.Id to Reservations.Id have no cross-database foreign keys. SecurityEvents.AccountId also intentionally has no local FK. Guid.Empty ActorId marks automated stock effects.\n\nSchemaVersions is created by the deployment tool in each database: Name nvarchar(160) primary key, Hash char(64), AppliedAt datetimeoffset. It is not part of the service EF model.\n'
    (OUT/'Data-Dictionary.md').write_text(md,encoding='utf-8')
    print('Generated 4-page ERD.pdf, four SVG diagrams, schema.json and Data-Dictionary.md')

if __name__=='__main__':build()
