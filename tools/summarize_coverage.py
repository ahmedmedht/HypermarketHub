"""Union source lines from the newest Cobertura report for each test project."""
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
files = {}
reports = []
for project in ('HypermarketHub.DomainTests', 'HypermarketHub.Tests', 'HypermarketHub.SqlTests'):
    candidates = list((ROOT / 'TestResults/Coverage' / project).rglob('coverage.cobertura.xml'))
    if not candidates:
        raise SystemExit(f'Missing coverage for {project}; run Run-Tests.ps1 -Suite Coverage first.')
    report = max(candidates, key=lambda path: path.stat().st_mtime)
    reports.append(report.relative_to(ROOT).as_posix())
    for cls in ET.parse(report).findall('.//class'):
        filename = cls.attrib['filename'].replace('\\', '/')
        if '/src/' in filename:
            filename = 'src/' + filename.split('/src/', 1)[1]
        elif (ROOT / 'src' / filename).is_file():
            filename = 'src/' + filename
        if not filename.startswith('src/') or '/obj/' in filename:
            continue
        lines = files.setdefault(filename, {})
        for line in cls.findall('./lines/line'):
            number = int(line.attrib['number'])
            lines[number] = lines.get(number, False) or int(line.attrib['hits']) > 0

def counts(lines):
    return sum(lines.values()), len(lines)

covered = sum(counts(lines)[0] for lines in files.values())
total = sum(len(lines) for lines in files.values())
if total == 0:
    raise SystemExit('No source lines found; inspect the report source roots.')
text = '# Measured source line coverage\n\n'
text += f'Latest complete local collection: **{covered}/{total} instrumented source lines ({covered/total:.1%})**. '
text += 'Hits are unioned by source file and line across all three test projects; overlapping assemblies are not counted twice. Async state-machine lines are included. This is line coverage, not branch coverage or proof that every behavior is correct. API startup paths and failure handling can remain uncovered.\n\n'
text += '| Source file | Covered / instrumented | Line coverage |\n|---|---:|---:|\n'
for name, lines in sorted(files.items()):
    hits, size = counts(lines)
    text += f'| {name} | {hits} / {size} | {hits/size:.1%} |\n'
text += '\nRegenerate after the full Coverage suite with `python tools/summarize_coverage.py`. Do not reuse old reports after source edits. The local reports used were:\n\n'
text += '\n'.join(f'- `{report}`' for report in reports) + '\n'
(ROOT / 'docs/Coverage-Summary.md').write_text(text, encoding='utf-8')
print(f'Source line coverage: {covered}/{total} ({covered/total:.1%}); docs/Coverage-Summary.md')
