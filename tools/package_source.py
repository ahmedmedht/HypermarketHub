"""Create a portable source archive without local credentials or build outputs."""
from pathlib import Path
import json
import zipfile
import hashlib

root=Path(__file__).resolve().parents[1]
output=root.parent/'HypermarketHub-Source.zip'
excluded={'.git','.local','.secrets','.vs','.idea','bin','obj','TestResults','artifacts','__pycache__','StrykerOutput','BenchmarkDotNet.Artifacts'}
files=[p for p in root.rglob('*') if p.is_file() and not (set(p.relative_to(root).parts)&excluded)
       and p.name!='.env' and p.suffix not in {'.pyc','.log','.user'} and not p.name.endswith('local.postman_environment.json')]

# Compare only against actual locally-generated secrets and never print them.
secret_values=[]
configuration=root/'.local/config.json'
if configuration.exists():
    values=json.loads(configuration.read_text(encoding='utf-8-sig'))
    secret_values=[str(v).encode() for k,v in values.items() if 'password' in k.lower() or k=='ServiceKey']
docker_environment=root/'.env'
if docker_environment.exists():
    for line in docker_environment.read_text(encoding='utf-8-sig').splitlines():
        key, separator, value=line.partition('=')
        if separator and ('PASSWORD' in key or key=='SERVICE_KEY') and value:
            secret_values.append(value.encode())
docker_demo=root/'.local/docker-demo.json'
if docker_demo.exists():
    values=json.loads(docker_demo.read_text(encoding='utf-8-sig'))
    secret_values.extend(str(v).encode() for k,v in values.items() if 'password' in k.lower())
for file in files:
    data=file.read_bytes()
    if any(secret in data for secret in secret_values):
        raise RuntimeError('A local secret was found in a distributable file: '+str(file.relative_to(root)))
    if file.suffix=='.pem':
        raise RuntimeError('Key files are not allowed in the portable archive.')
with zipfile.ZipFile(output,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=9) as archive:
    for file in sorted(files):archive.write(file,Path('HypermarketHub')/file.relative_to(root))
with zipfile.ZipFile(output) as archive:
    assert archive.testzip() is None
    assert len(archive.namelist())==len(files)
print(json.dumps({'archive':str(output),'files':len(files),'bytes':output.stat().st_size,'sha256':hashlib.sha256(output.read_bytes()).hexdigest(),'localSecretScan':'passed'},indent=2))
